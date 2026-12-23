using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite;
using NetTopologySuite.Geometries;
using NetTopologySuite.IO;
using NetTopologySuite.Operation.Union;
using OreBrain.Data;

namespace OreBrain.Services;

/// <summary>
/// Property packs, stage 1 (2026-12-23, Knowledge Base\2026-12-23-property-packs-plan.md). Builds Companies / Properties / PropertyBlocks:
/// - from the holder map's file (App_Data/claim-holders.json.gz, Services/Holders.cs): every company (never a private holder), and as a first
///   guess one property per group of its blocks lying within ~500 m of each other, named "Company – Township" from MlasClaims;
/// - from the highlight sets: each own (not neighbour) property with an outline, once per name, Locked (curated by hand).
/// A rebuild replaces the auto properties only; Locked ones stay. The pack = counts of public data inside the outline and the badge
/// (full: holes and 20+ assay rows read from those holes' reports; partial: holes only; map: no recorded holes). Counts only: the layers
/// that show the rows (gold on holes etc.) keep the card's rules (held reports, IsTest, checked values) when they are built.
/// </summary>
public static class PropertyPacks
{
    const double Near = 0.0055;   // ~500 m (a little more north-south, a little less east-west): blocks this close are one property
    static readonly GeometryFactory Gf = NtsGeometryServices.Instance.CreateGeometryFactory(srid: 4326);

    public static async Task<string> BuildAsync(AppDbContext db, IWebHostEnvironment env, CancellationToken ct = default)
    {
        var t0 = DateTime.UtcNow;
        var path = Path.Combine(env.ContentRootPath, "App_Data", "claim-holders.json.gz");
        if (!File.Exists(path)) return "No holder map yet: build it first (Admin › Public map layers › Build the holder map).";
        Holders.Book book;
        await using (var f = File.OpenRead(path))
        await using (var z = new GZipStream(f, CompressionMode.Decompress))
            book = (await JsonSerializer.DeserializeAsync<Holders.Book>(z, cancellationToken: ct))!;

        // townships: every claim's inside point by client number (MlasClaims, " 100 413247 " = spaces round each number)
        var byClient = new Dictionary<string, List<(double Lat, double Lon, string Twp)>>();
        foreach (var c in await db.MlasClaims.AsNoTracking().Where(c => c.Township != null && c.Clients != null)
                     .Select(c => new { c.Clients, c.Township, c.Lat, c.Lon }).ToListAsync(ct))
            foreach (var id in c.Clients!.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (!byClient.TryGetValue(id, out var l)) byClient[id] = l = [];
                l.Add((c.Lat, c.Lon, c.Township!));
            }

        // companies
        var companies = await db.Companies.ToDictionaryAsync(c => c.MlasClient ?? "#" + c.Id, ct);
        foreach (var h in book.Holders.Where(h => h.Type != "private"))
        {
            if (!companies.TryGetValue(h.Id, out var co)) { co = new Company { MlasClient = h.Id }; db.Companies.Add(co); companies[h.Id] = co; }
            co.Name = h.Name; co.Type = h.Type; co.Ha = h.Ha; co.Pieces = h.Pieces.Values.Sum(); co.UpdatedUtc = DateTime.UtcNow;
        }
        await db.SaveChangesAsync(ct);

        // the auto properties go; Locked ones (hand-edited, or from a set) stay
        await db.Properties.Where(p => p.Source == "holder" && !p.Locked).ExecuteDeleteAsync(ct);
        var kept = await db.Properties.AsNoTracking().Where(p => p.Source == "holder").Select(p => new { p.CompanyId, p.Outline }).ToListAsync(ct);
        var slugs = new HashSet<string>(await db.Properties.Select(p => p.Slug).ToListAsync(ct));

        var rd = new WKBReader(NtsGeometryServices.Instance);
        var made = new List<OreProperty>();
        foreach (var h in book.Holders.Where(h => h.Type != "private" && h.Blocks.Count > 0))
        {
            var co = companies[h.Id];
            var polys = h.Blocks.Select(b => (B: b, G: (Polygon)rd.Read(b.Wkb))).ToList();
            // join blocks within ~500 m (union-find over the pairs whose boxes come that close)
            var up = Enumerable.Range(0, polys.Count).ToArray();
            int Root(int i) { while (up[i] != i) i = up[i] = up[up[i]]; return i; }
            for (var i = 0; i < polys.Count; i++)
            {
                var ei = polys[i].G.EnvelopeInternal.Copy(); ei.ExpandBy(Near);
                for (var j = i + 1; j < polys.Count; j++)
                    if (ei.Intersects(polys[j].G.EnvelopeInternal) && Root(i) != Root(j) && polys[i].G.IsWithinDistance(polys[j].G, Near)) up[Root(j)] = Root(i);
            }
            byClient.TryGetValue(h.Id, out var pts);
            foreach (var grp in Enumerable.Range(0, polys.Count).GroupBy(Root))
            {
                var parts = grp.Select(i => polys[i]).OrderByDescending(x => x.B.Ha).ToList();
                var outline = Mlas.Geographic(parts.Count == 1 ? parts[0].G : UnaryUnionOp.Union(parts.Select(x => (Geometry)x.G).ToList()));
                if (kept.Any(k => k.CompanyId == co.Id && k.Outline is not null && k.Outline.Intersects(outline))) continue;   // a hand-made one covers it
                var twps = pts is null ? [] : pts.Where(p => outline.EnvelopeInternal.Contains(p.Lon, p.Lat) && outline.Contains(Gf.CreatePoint(new Coordinate(p.Lon, p.Lat))))
                    .GroupBy(p => p.Twp).OrderByDescending(g => g.Count()).Select(g => Title(g.Key)).Take(3).ToList();
                var name = co.Name + " – " + (twps.Count > 0 ? twps[0] : $"{parts[0].B.Lat:0.00}, {parts[0].B.Lon:0.00}");
                made.Add(new OreProperty
                {
                    Name = name, Slug = Unique(slugs, ClientSites.Slug(name)), NameFrom = "auto", Source = "holder", CompanyId = co.Id,
                    Townships = twps.Count > 0 ? string.Join(", ", twps) : null, Outline = outline,
                    Lat = parts[0].B.Lat, Lon = parts[0].B.Lon, Ha = Math.Round(parts.Sum(x => x.B.Ha), 1), BlockCount = parts.Count,
                    Blocks = parts.Select(x => new PropertyBlock { Outline = Mlas.Geographic(x.G), Ha = x.B.Ha, Lat = x.B.Lat, Lon = x.B.Lon }).ToList(),
                });
            }
        }

        // the highlight sets' own properties, once per name
        var setProps = await db.HighlightProperties.AsNoTracking().Where(p => !p.IsNeighbour && p.Outline != null).OrderBy(p => p.Id).ToListAsync(ct);
        var have = await db.Properties.Where(p => p.Source == "set").ToListAsync(ct);
        foreach (var hp in setProps.GroupBy(p => p.Name).Select(g => g.First()))
        {
            var p = have.FirstOrDefault(x => x.HighlightPropertyId == hp.Id) ?? have.FirstOrDefault(x => x.Name == hp.Name);
            if (p is null) { p = new OreProperty { Name = hp.Name, Slug = Unique(slugs, ClientSites.Slug(hp.Name)), Source = "set", NameFrom = "set", Locked = true }; db.Properties.Add(p); }
            if (p.NameFrom == "hand") { p.HighlightPropertyId = hp.Id; continue; }   // set by hand (Admin › Properties › Edit): the set doesn't overwrite it
            var o = Mlas.Geographic(hp.Outline!);
            p.HighlightPropertyId = hp.Id; p.Operator = hp.Operator; p.Outline = o;
            p.CompanyId = hp.MlasClient is not null && companies.TryGetValue(hp.MlasClient, out var co) ? co.Id : null;
            p.Townships = hp.MlasTownships; p.Ha = Math.Round(Ha(o), 1);
            var c = o.InteriorPoint; p.Lat = Math.Round(c.Y, 5); p.Lon = Math.Round(c.X, 5);
            var polys = o is MultiPolygon m ? m.Geometries.OfType<Polygon>().ToList() : o is Polygon one ? [one] : [];
            p.BlockCount = polys.Count; p.UpdatedUtc = DateTime.UtcNow;
            if (p.Id != 0) await db.PropertyBlocks.Where(b => b.PropertyId == p.Id).ExecuteDeleteAsync(ct);
            p.Blocks = polys.Select(x => new PropertyBlock { Outline = Mlas.Geographic(x), Ha = Math.Round(Ha(x), 1), Lat = Math.Round(x.InteriorPoint.Y, 5), Lon = Math.Round(x.InteriorPoint.X, 5) }).ToList();
        }
        await db.SaveChangesAsync(ct);

        db.ChangeTracker.AutoDetectChangesEnabled = false;
        foreach (var chunk in made.Chunk(300)) { db.Properties.AddRange(chunk); await db.SaveChangesAsync(ct); db.ChangeTracker.Clear(); }
        db.ChangeTracker.AutoDetectChangesEnabled = true;
        return $"{companies.Count:N0} companies, {made.Count:N0} auto properties from {book.Holders.Where(h => h.Type != "private").Sum(h => h.Blocks.Count):N0} blocks, " +
               $"{setProps.Select(p => p.Name).Distinct().Count()} from highlight sets; holder map of {book.BuiltUtc:yyyy-MM-dd}; {(DateTime.UtcNow - t0).TotalSeconds:N0} s.";
    }

    /// <summary>Counts the public data inside one property's outline and sets its badge.</summary>
    public static async Task PackAsync(AppDbContext db, int id, CancellationToken ct = default)
    {
        var conn = db.Database.GetDbConnection();
        if (conn.State != System.Data.ConnectionState.Open) await conn.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandTimeout = 120;
        cmd.CommandText = """
            DECLARE @g geography = (SELECT Outline.MakeValid() FROM Properties WHERE Id = @id);
            IF @g IS NULL BEGIN SELECT 0,0,0,0,0,0; RETURN; END
            SELECT h.TechId, h.LengthM, h.Dip, h.Azimuth INTO #h FROM DrillHoles h WHERE h.Shape.STIntersects(@g) = 1;
            SELECT (SELECT COUNT(*) FROM #h),
                   (SELECT COUNT(*) FROM #h WHERE LengthM > 0 AND Dip IS NOT NULL AND Azimuth IS NOT NULL),
                   (SELECT COUNT(*) FROM Facts f JOIN SourceDocs d ON d.Id = f.SourceDocId
                     WHERE f.Kind = 'assay' AND f.IsTest = 0 AND EXISTS (SELECT 1 FROM #h WHERE #h.TechId IS NOT NULL AND (d.TechId = #h.TechId OR d.TechId LIKE #h.TechId + '-%'))),
                   (SELECT COUNT(*) FROM Facts f JOIN SourceDocs d ON d.Id = f.SourceDocId
                     WHERE f.Kind = 'assay' AND f.IsTest = 1 AND EXISTS (SELECT 1 FROM #h WHERE #h.TechId IS NOT NULL AND (d.TechId = #h.TechId OR d.TechId LIKE #h.TechId + '-%'))),
                   (SELECT COUNT(*) FROM MdiOccurrences m WHERE m.Shape.STIntersects(@g) = 1),
                   (SELECT COUNT(*) FROM AssessmentFiles a WHERE a.Shape.STIntersects(@g) = 1);
            DROP TABLE #h;
            """;
        var p = cmd.CreateParameter(); p.ParameterName = "@id"; p.Value = id; cmd.Parameters.Add(p);
        int[] n = new int[6];
        await using (var r = await cmd.ExecuteReaderAsync(ct))
            if (await r.ReadAsync(ct)) for (var i = 0; i < 6; i++) n[i] = Convert.ToInt32(r.GetValue(i), CultureInfo.InvariantCulture);
        var prop = await db.Properties.FirstAsync(x => x.Id == id, ct);
        prop.Holes = n[0]; prop.HolePaths = n[1]; prop.AssayRows = n[2] + n[3]; prop.AssayRowsUnchecked = n[3]; prop.Showings = n[4]; prop.Reports = n[5];
        prop.Detail = n[0] == 0 ? "map" : n[2] + n[3] >= 20 ? "full" : "partial";
        prop.PackUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>A property this login may open: auto properties (public record) for every DataRoom login; a set's property only for logins that may
    /// open a set holding it (the set switch's own rule, so an Ore Group-only login never sees Kirkland Gold's ground).</summary>
    public static async Task<OreProperty?> FindAsync(HttpContext h, AppDbContext db, string slug)
    {
        var p = await db.Properties.AsNoTracking().Include(x => x.Company).FirstOrDefaultAsync(x => x.Slug == slug);
        if (p is null || p.Source != "set") return p;
        var sets = (await HighlightSets.AllowedAsync(h, db)).Select(s => s.Id).ToList();
        return await db.HighlightProperties.AnyAsync(x => x.Name == p.Name && !x.IsNeighbour && sets.Contains(x.SetId)) ? p : null;
    }

    public static void Map(WebApplication app)
    {
        // the pack of one property for the 3D view (wwwroot/assets/ob-pack.js): outline, counts, gold down the holes, the reports on the ground
        app.MapGet("/api/pack/{slug}", async (string slug, HttpContext h, AppDbContext db, IWebHostEnvironment env, CancellationToken ct) =>
        {
            h.Response.Headers.CacheControl = "private, no-store";
            if (await FindAsync(h, db, slug) is not { Outline: { } o } p) return Results.NotFound();
            var holes = await db.DrillHoles.AsNoTracking().Where(x => x.Shape != null && x.Shape.Intersects(o)).ToListAsync(ct);
            var (gold, note) = await PackGold.ReadAsync(db, env, holes, null, o, ct);
            var reps = await db.AssessmentFiles.AsNoTracking().Where(a => a.Shape != null && a.Shape.Intersects(o))
                .OrderByDescending(a => a.YearTo ?? a.YearFrom).Select(a => new { a.TechId, a.YearFrom, a.YearTo, a.WorkGroup, a.PerformedFor, a.InfoLink }).Take(400).ToListAsync(ct);
            var drilled = reps.Where(r => r.WorkGroup != null && r.WorkGroup.Contains("Drill", StringComparison.OrdinalIgnoreCase)).Select(r => r.TechId).ToHashSet();
            return Results.Json(new
            {
                slug = p.Slug, name = p.Name, source = p.Source, company = p.Company?.Name, op = p.Operator, townships = p.Townships, ha = p.Ha, blocks = p.BlockCount,
                detail = p.Detail, packed = p.PackUtc, holes = p.Holes, paths = p.HolePaths, assays = p.AssayRows, @unchecked = p.AssayRowsUnchecked, showings = p.Showings, reports = p.Reports,
                outline = HighlightSets.GeoJson(o), checkedOnly = PropertyFacts.CheckedOnly, test = env.IsDevelopment() && !PropertyFacts.CheckedOnly,
                gold = new { note, holes = gold.Select(g => new { g.Id, g.Name, g.Lat, g.Lon, g.Length, g.Az, g.Dip, @out = g.Out, s = g.Samples.Select(x => new object[] { x.From, x.To, x.Gpt, x.Report, x.Page, x.Checked ? 1 : 0 }) }) },
                list = reps.Take(60).Select(r => new { id = r.TechId, y0 = r.YearFrom, y1 = r.YearTo, work = r.WorkGroup, who = PublicGeo.Firms(r.PerformedFor), link = r.InfoLink, drill = drilled.Contains(r.TechId) }),
            });
        }).RequireAuthorization("DataRoom");

        // why gold readings don't show (Admins: the method stays in-house): counts per reason, unmatched hole names per report beside its collars
        app.MapGet("/api/pack/{slug}/why", async (string slug, HttpContext h, AppDbContext db, IWebHostEnvironment env, CancellationToken ct) =>
        {
            if (await FindAsync(h, db, slug) is not { Outline: { } o }) return Results.NotFound();
            var holes = await db.DrillHoles.AsNoTracking().Where(x => x.Shape != null && x.Shape.Intersects(o)).ToListAsync(ct);
            var why = new Dictionary<string, object>();
            var (_, note) = await PackGold.ReadAsync(db, env, holes, why, o, ct);
            why["note"] = note;
            return Results.Json(why);
        }).RequireAuthorization("Admin");
    }

    /// <summary>The 3D view's box for a property: its outline plus ~1 km, kept within the viewer's 10 km limit round the centre.</summary>
    public static string Box3d(OreProperty p, double? atLat = null, double? atLon = null)
    {
        var e = p.Outline?.EnvelopeInternal ?? new Envelope(p.Lon, p.Lon, p.Lat, p.Lat);
        double padLat = 0.009, padLon = 0.009 / Math.Cos(p.Lat * Math.PI / 180), maxLat = 0.044, maxLon = 0.044 / Math.Cos(p.Lat * Math.PI / 180);
        double w = e.MinX - padLon, eX = e.MaxX + padLon, s = e.MinY - padLat, n = e.MaxY + padLat;
        // too big for one view: a 10 km window round the given spot (a Best gold click, the drilling's middle), kept on the property where it can be
        double cLon = Math.Clamp(atLon ?? p.Lon, Math.Min(w + maxLon, eX - maxLon), Math.Max(w + maxLon, eX - maxLon));
        double cLat = Math.Clamp(atLat ?? p.Lat, Math.Min(s + maxLat, n - maxLat), Math.Max(s + maxLat, n - maxLat));
        if (eX - w > 2 * maxLon) { w = cLon - maxLon; eX = cLon + maxLon; }
        if (n - s > 2 * maxLat) { s = cLat - maxLat; n = cLat + maxLat; }
        return string.Join(",", new[] { w, s, eX, n }.Select(v => v.ToString("0.0000", CultureInfo.InvariantCulture)));
    }

    /// <summary>The 3D box for a property, round <paramref name="at"/> ("lat,lon") when given, else (for one wider than the view) round the middle of its
    /// recorded drilling: that is where the gold is placed.</summary>
    public static async Task<string> Box3dAsync(AppDbContext db, OreProperty p, string? at)
    {
        var bits = (at ?? "").Split(',');
        if (bits.Length == 2 && double.TryParse(bits[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var la) && double.TryParse(bits[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var lo)
            && p.Outline is { } o0 && o0.EnvelopeInternal is var e0 && la > e0.MinY - .05 && la < e0.MaxY + .05 && lo > e0.MinX - .05 && lo < e0.MaxX + .05)
            return Box3d(p, la, lo);
        if (p.Outline is not { } o) return Box3d(p);
        var spots = await db.DrillHoles.AsNoTracking().Where(x => x.Shape != null && x.Shape.Intersects(o)).Select(x => new { x.Lat, x.Lon }).ToListAsync();
        if (spots.Count == 0) return Box3d(p);
        static double Mid(IEnumerable<double> v) { var a = v.OrderBy(x => x).ToList(); return a[a.Count / 2]; }
        return Box3d(p, Mid(spots.Select(x => x.Lat)), Mid(spots.Select(x => x.Lon)));
    }

    /// <summary>Typed claim numbers → MLAS ids: "122210", "lease 108929", "LEA-108929", "PAT-12345", "MLO-7"; commas, spaces or new lines between.</summary>
    public static List<string> ClaimIds(string? text)
    {
        var ids = new List<string>();
        foreach (Match m in Regex.Matches(text ?? "", @"(?:\b(lease|patent|licence|license)\s*#?\s*(\d+))|\b((?:LEA|PAT|MLO)-\d+)|\b(\d{3,})\b", RegexOptions.IgnoreCase))
        {
            var id = m.Groups[1].Success ? Mlas.IdOf(m.Groups[1].Value.ToLowerInvariant().Replace("license", "licence"), m.Groups[2].Value)
                   : m.Groups[3].Success ? m.Groups[3].Value.ToUpperInvariant() : m.Groups[4].Value;
            if (!ids.Contains(id, StringComparer.OrdinalIgnoreCase)) ids.Add(id);
        }
        return ids;
    }

    /// <summary>A hand override of one property (Graham 2026-12-23: "Allow me to do a manual override"): name, company (an MLAS holder, or one typed in that the
    /// province doesn't list, e.g. Kirkland Gold), operator and claim list. With a claim list the outline is those pieces only. The property becomes Locked +
    /// NameFrom "hand": a rebuild of the list, or of its highlight set, leaves it as set here. Packs it again at the end.</summary>
    public static async Task<string> OverrideAsync(AppDbContext db, int id, string name, string? company, string? op, string? claims, CancellationToken ct = default)
    {
        var p = await db.Properties.Include(x => x.Blocks).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new InvalidOperationException("No such property.");
        var note = new List<string>();
        if (!string.IsNullOrWhiteSpace(name) && name.Trim() != p.Name)
        {
            p.Name = name.Trim();
            var slugs = new HashSet<string>(await db.Properties.Where(x => x.Id != id).Select(x => x.Slug).ToListAsync(ct));
            p.Slug = Unique(slugs, ClientSites.Slug(p.Name));
        }
        company = company?.Trim();
        if (string.IsNullOrEmpty(company)) p.CompanyId = null;
        else
        {
            var co = await db.Companies.Where(c => c.Name == company).OrderBy(c => c.MlasClient == null).FirstOrDefaultAsync(ct);
            if (co is null) { co = new Company { Name = company, Type = "manual" }; db.Companies.Add(co); await db.SaveChangesAsync(ct); note.Add($"new company \"{company}\" (not on the MLAS register)"); }
            p.CompanyId = co.Id;
        }
        p.Operator = string.IsNullOrWhiteSpace(op) ? null : op.Trim();
        var ids = ClaimIds(claims);
        p.Claims = ids.Count == 0 ? null : string.Join(", ", ids);
        if (ids.Count > 0)
        {
            var (found, missing) = await Mlas.ByNumbersAsync(db, ids, ct);
            if (found.Count == 0) throw new InvalidOperationException("None of those numbers is on MLAS today: nothing changed.");
            // cell claims less any lease or patent in their cell (boundary-cell claims: MLAS draws the whole cell)
            var box = new Envelope(); foreach (var f in found) if (f.Outline is not null) box.ExpandToInclude(f.Outline.EnvelopeInternal);
            var prior = await Mlas.LeasesAndPatentsAsync(box, ct);
            var cut = 0.0;
            var parts = found.Where(f => f.Outline is not null).Select(f =>
            {
                if (f.Kind != "claim" || prior is null || !prior.Intersects(f.Outline!)) return f.Outline!;
                var left = Mlas.Slivers(f.Outline!.Difference(prior)); cut += Ha(f.Outline!) - Ha(left); return left;
            }).Where(g => !g.IsEmpty).ToList();
            var o = Mlas.Geographic(Mlas.UnionOf(parts)!);
            o = o is MultiPolygon or Polygon ? o : Mlas.Geographic(o.Buffer(0));
            p.Outline = o; p.Ha = Math.Round(Ha(o), 1);
            var c = o.InteriorPoint; p.Lat = Math.Round(c.Y, 5); p.Lon = Math.Round(c.X, 5);
            p.Townships = string.Join(", ", found.Select(f => f.Township).OfType<string>().Distinct().OrderBy(x => x)) is { Length: > 0 } tw ? tw : p.Townships;
            var polys = o is MultiPolygon m ? m.Geometries.OfType<Polygon>().ToList() : o is Polygon one ? [one] : [];
            db.PropertyBlocks.RemoveRange(p.Blocks);
            p.Blocks = polys.Select(x => new PropertyBlock { Outline = Mlas.Geographic(x), Ha = Math.Round(Ha(x), 1), Lat = Math.Round(x.InteriorPoint.Y, 5), Lon = Math.Round(x.InteriorPoint.X, 5) }).ToList();
            p.BlockCount = polys.Count;
            note.Add($"{found.Count} pieces, {p.Ha:N1} ha in {p.BlockCount} block{(p.BlockCount == 1 ? "" : "s")}" + (cut > .05 ? $" ({cut:N1} ha of claim cells already under leases or patents left out)" : ""));
            if (missing.Count > 0) note.Add($"not on MLAS: {string.Join(", ", missing.Take(10))}");
        }
        p.Locked = true; p.NameFrom = "hand"; p.UpdatedUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        await PackAsync(db, p.Id, ct);
        return $"Saved {p.Name}" + (note.Count > 0 ? ": " + string.Join("; ", note) : "") + ".";
    }

    static string Unique(HashSet<string> taken, string slug)
    {
        if (slug.Length > 120) slug = slug[..120].TrimEnd('-');
        var s = slug; for (var i = 2; !taken.Add(s); i++) s = slug + "-" + i;
        return s;
    }
    // MLAS townships are upper case: "MCCOOL" → "McCool"; unsurveyed "BMA 528 862" (basic map areas) keeps its letters
    static string Title(string t)
    {
        if (t.StartsWith("BMA ", StringComparison.OrdinalIgnoreCase)) return "BMA" + t[3..];
        var s = CultureInfo.InvariantCulture.TextInfo.ToTitleCase(t.ToLowerInvariant());
        return System.Text.RegularExpressions.Regex.Replace(s, @"\bMc([a-z])", m => "Mc" + char.ToUpperInvariant(m.Groups[1].Value[0]));
    }
    static double Ha(Geometry g)   // flat-grid area at the shape's latitude: fine for a property-sized outline
    {
        var lat = g.Centroid.Y * Math.PI / 180;
        return g.Area * 111_320 * 111_320 * Math.Cos(lat) / 10_000;
    }
}
