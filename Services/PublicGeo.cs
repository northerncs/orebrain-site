using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite;
using NetTopologySuite.Geometries;
using NetTopologySuite.Index.Strtree;
using NetTopologySuite.Simplify;
using OreBrain.Data;

namespace OreBrain.Services;

/// <summary>
/// The public Ontario base layers (ore-brain-plan.md §5): OGS bedrock geology, faults and the Mineral Deposit Inventory, read from the
/// province's GeologyOntario map service (free public data, same LIO server as MLAS) into orebrain_dev, then served to /map fast:
/// kept in memory with a spatial index, cut to the map's box, simplified to the zoom and with pieces smaller than a few pixels left
/// out, so the whole province opens at low detail and gains detail as you zoom in. Every popup names its source (GeoSource).
/// </summary>
public static class PublicGeo
{
    public const string Service = "https://ws.lioservices.lrc.gov.on.ca/arcgis2/rest/services/GeologyOntario/GeologyOntario_Map/MapServer";
    const string Publisher = "Ontario Geological Survey (Ministry of Mines), via the GeologyOntario map service";
    // Not the Open Government Licence (audit 2026-12-22, LIC-1): GeologyOntario's layers come under the ministry's own terms of use; the AFRI
    // index states no licence. Ask the ministry before selling anything built on them (the licence email). Shown in Admin › Public map layers.
    public const string Crown = "© King's Printer for Ontario";
    static string LicenceOf(string key) => key == "afri" ? Crown + "; no licence stated" : Crown + "; Ministry of Mines terms of use (GeologyOntario)";
    public static readonly (string Key, int Layer, string Name)[] Layers =
    [
        ("bedrock", 57, "Bedrock geology of Ontario (OGS, about 1:250 000)"),
        ("faults", 54, "Fault lines of Ontario (OGS)"),
        ("mdi", 46, "Ontario Mineral Deposit Inventory (MDI) – mines, deposits, prospects and occurrences"),
        ("drill", 47, "Ontario Drill Hole Database – drill-hole collars (OGS)"),
        ("afri", 50, "Assessment File Research Imaging (AFRI) index – assessment file areas (OGS)"),
    ];
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(3) };
    static readonly GeometryFactory Gf = NtsGeometryServices.Instance.CreateGeometryFactory(srid: 4326);
    static readonly SemaphoreSlim Gate = new(1, 1);

    // ---------- loading ----------
    /// <summary>Replaces one layer's rows with a fresh read of the public service and records its source. Minutes for bedrock.</summary>
    public static async Task<string> LoadAsync(AppDbContext db, string key, CancellationToken ct = default, string? contentRoot = null)
    {
        var (_, layer, name) = Layers.First(l => l.Key == key);
        await Gate.WaitAsync(ct);
        try
        {
            db.ChangeTracker.AutoDetectChangesEnabled = false;
            int n = 0;
            var batch = new List<object>();
            async Task Flush() { if (batch.Count == 0) return; db.AddRange(batch); await db.SaveChangesAsync(ct); db.ChangeTracker.Clear(); batch.Clear(); }
            switch (key)
            {
                case "bedrock":
                    await db.OgsBedrocks.ExecuteDeleteAsync(ct);
                    foreach (var (a, g) in await QueryAsync(layer, "OBJECTID,TYPE_ALL,TYPE_P,UNITNAME_P,ROCKTYPE_P,STRAT_P,EON_P,ERA_P,PERIOD_P,PROVINCE_P", 0.0005, ct))
                    {
                        if (g is null) continue;
                        var rock = S(a, "ROCKTYPE_P", 400);
                        batch.Add(new OgsBedrock
                        {
                            Id = (int)(double)a["OBJECTID"]!, TypeAll = S(a, "TYPE_ALL", 40), TypeP = S(a, "TYPE_P", 20), UnitName = S(a, "UNITNAME_P", 200),
                            RockType = rock, Strat = S(a, "STRAT_P", 200), Eon = S(a, "EON_P", 60), Era = S(a, "ERA_P", 80), Period = S(a, "PERIOD_P", 100),
                            Province = S(a, "PROVINCE_P", 60), Group = GroupOf(rock, S(a, "EON_P", 60)), Shape = g,
                        });
                        n++;
                        if (batch.Count >= 500) await Flush();
                    }
                    break;
                case "faults":
                    await db.OgsFaults.ExecuteDeleteAsync(ct);
                    foreach (var (a, g) in await QueryAsync(layer, "OBJECTID,FEATURE,TYPE,LABEL", 0.0005, ct))
                    {
                        if (g is null) continue;
                        batch.Add(new OgsFault { Id = (int)(double)a["OBJECTID"]!, Feature = S(a, "FEATURE", 60), Type = S(a, "TYPE", 20), Label = S(a, "LABEL", 120), Shape = g });
                        n++;
                        if (batch.Count >= 1000) await Flush();
                    }
                    break;
                case "mdi":
                    await db.MdiOccurrences.ExecuteDeleteAsync(ct);
                    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var (a, _) in await QueryAsync(layer, "MDI_IDENT,NAME,ALL_NAMES,STATUS,CLASS,PRIMARY_COMMODITIES,SECONDARY_COMMODITIES,RGP_DISTRICT,TOWNSHIP,LATITUDE_DD,LONGITUDE_DD,INFO_LINK", null, ct, geometry: false))
                    {
                        var id = S(a, "MDI_IDENT", 20);
                        if (id is null || !seen.Add(id) || a["LATITUDE_DD"] is null || a["LONGITUDE_DD"] is null) continue;
                        double lat = (double)a["LATITUDE_DD"]!, lon = (double)a["LONGITUDE_DD"]!;
                        if (lat is < 41 or > 57.5 || lon is < -96 or > -73) continue;
                        batch.Add(new MdiOccurrence
                        {
                            MdiId = id, Name = PersonNames.Keep(S(a, "NAME", 200)), AllNames = PersonNames.KeepAll(S(a, "ALL_NAMES", 1000)),   // people's names left out (PersonNames)
                            Status = S(a, "STATUS", 60), Class = S(a, "CLASS", 60),
                            Primary = S(a, "PRIMARY_COMMODITIES", 300), Secondary = S(a, "SECONDARY_COMMODITIES", 300), District = S(a, "RGP_DISTRICT", 80),
                            Township = S(a, "TOWNSHIP", 80), Lat = Math.Round(lat, 6), Lon = Math.Round(lon, 6), InfoLink = S(a, "INFO_LINK", 300),
                            Shape = Gf.CreatePoint(new Coordinate(lon, lat)),
                        });
                        n++;
                        if (batch.Count >= 2000) await Flush();
                    }
                    break;
                case "drill":
                    await db.DrillHoles.ExecuteDeleteAsync(ct);
                    var holes = new HashSet<int>();
                    foreach (var (a, _) in await QueryAsync(layer, "HOLE_IDENT,TECH_ID,HOLE_TYPE,COMPANY_HOLE_IDENT,COMPANY_NAME,PROPERTY_NAME,YEAR_DRILLED,LENGTH,LENGTH_UNIT,AZIMUTH,DIP,ELEMENTS,TOWNSHIP,RGP_DISTRICT,LATITUDE_DD,LONGITUDE_DD,INFO_LINK", null, ct, geometry: false))
                    {
                        if (a["HOLE_IDENT"] is null || a["LATITUDE_DD"] is null || a["LONGITUDE_DD"] is null) continue;
                        var hid = (int)(double)a["HOLE_IDENT"]!;
                        double lat = (double)a["LATITUDE_DD"]!, lon = (double)a["LONGITUDE_DD"]!;
                        if (!holes.Add(hid) || lat is < 41 or > 57.5 || lon is < -96 or > -73) continue;
                        double? len = N(a, "LENGTH");
                        if (len is not null && S(a, "LENGTH_UNIT", 5) is "FT" or "F") len = Math.Round(len.Value * 0.3048, 1);
                        batch.Add(new DrillHole
                        {
                            Id = hid, TechId = S(a, "TECH_ID", 20), HoleType = S(a, "HOLE_TYPE", 60), CompanyHoleId = S(a, "COMPANY_HOLE_IDENT", 60),
                            Company = S(a, "COMPANY_NAME", 200), Property = S(a, "PROPERTY_NAME", 200), Year = (int?)N(a, "YEAR_DRILLED"), LengthM = len,
                            Azimuth = N(a, "AZIMUTH"), Dip = N(a, "DIP"), Elements = S(a, "ELEMENTS", 300), Township = S(a, "TOWNSHIP", 80),
                            District = S(a, "RGP_DISTRICT", 80), Lat = Math.Round(lat, 6), Lon = Math.Round(lon, 6), InfoLink = S(a, "INFO_LINK", 300),
                            Shape = Gf.CreatePoint(new Coordinate(lon, lat)),
                        });
                        n++;
                        if (batch.Count >= 5000) await Flush();
                    }
                    break;
                case "afri":
                    await db.AssessmentFiles.ExecuteDeleteAsync(ct);
                    foreach (var (a, g) in await QueryAsync(layer, "OBJECTID,TECH_ID,SUBMISSION_TYPE,PERFORMED_FOR,PROPERTY,PRIMARY_TOWNSHIP,RGP_DISTRICT,YEAR_FROM,YEAR_TO,COMMODITIES,FILE_IDENTIFIERS,WORK_TYPE,WORK_TYPE_GROUP,INFO_LINK", 0.0005, ct))
                    {
                        if (g is null || S(a, "TECH_ID", 20) is not { } tid) continue;
                        var e = g.EnvelopeInternal;
                        batch.Add(new AssessmentFile
                        {
                            Id = (int)(double)a["OBJECTID"]!, TechId = tid, SubmissionType = S(a, "SUBMISSION_TYPE", 60), PerformedFor = S(a, "PERFORMED_FOR", 300),
                            Property = S(a, "PROPERTY", 300), Township = S(a, "PRIMARY_TOWNSHIP", 80), District = S(a, "RGP_DISTRICT", 80),
                            YearFrom = (int?)N(a, "YEAR_FROM"), YearTo = (int?)N(a, "YEAR_TO"), Commodities = S(a, "COMMODITIES", 300), FileIds = S(a, "FILE_IDENTIFIERS", 400),
                            WorkType = S(a, "WORK_TYPE", 1000), WorkGroup = S(a, "WORK_TYPE_GROUP", 200), InfoLink = S(a, "INFO_LINK", 300),
                            MinLon = e.MinX, MinLat = e.MinY, MaxLon = e.MaxX, MaxLat = e.MaxY, Shape = g,
                        });
                        n++;
                        if (batch.Count >= 1000) await Flush();
                    }
                    break;
            }
            await Flush();
            if (key == "drill" && contentRoot is not null) await FixHolePositionsAsync(db, contentRoot, ct);   // Data/Seed/hole-positions.json
            db.ChangeTracker.AutoDetectChangesEnabled = true;
            var src = await db.GeoSources.FirstOrDefaultAsync(s => s.Key == key, ct) ?? db.GeoSources.Add(new GeoSource { Key = key }).Entity;
            src.Name = name; src.Url = $"{Service}/{layer}"; src.Publisher = Publisher; src.Licence = LicenceOf(key);
            src.RetrievedUtc = DateTime.UtcNow; src.Rows = n;
            src.Note = key switch
            {
                "mdi" => "Points from the inventory's own latitude/longitude (NAD83).",
                "drill" => "Collars from the database's own latitude/longitude (NAD83); lengths in metres. Hole logs stay on the province's site.",
                "afri" => "Index records and work areas only (outlines simplified to about 50 m); the report PDFs stay on the province's site.",
                _ => "Lines simplified to about 50 m when loaded (the maps are about 1:250 000).",
            };
            await db.SaveChangesAsync(ct);
            Cache.TryRemove(key, out _);
            return $"{name}: {n:N0} rows";
        }
        finally { db.ChangeTracker.AutoDetectChangesEnabled = true; Gate.Release(); }
    }

    /// <summary>Our colour group for a bedrock unit: Phanerozoic = "paleozoic"; otherwise keyword rules on the lead rock name (the text
    /// up to the first comma, colon or semicolon), since the rest lists minor rocks. Simple on purpose; the full text is in the popup.</summary>
    public static string GroupOf(string? rock, string? eon = null)
    {
        if ((eon ?? "").Contains("PHANEROZOIC", StringComparison.OrdinalIgnoreCase)) return "paleozoic";
        var r = (rock ?? "").ToLowerInvariant().Trim();
        var lead = r.Split([',', ';', ':'])[0];
        bool L(params string[] w) => w.Any(lead.Contains);
        if (r.StartsWith("marble, chert, iron formation") || L("iron formation", "taconite")) return "ironfm";
        if (L("ultramafic", "peridotite", "pyroxenite") && !L("gabbro", "diorite")) return "ultramafic";
        if (L("carbonatite", "syenite", "ijolite", "alkalic", "martison")) return "alkalic";
        if (L("gneiss", "migmatite", "tectonite")) return "gneiss";
        if (L("granit", "tonalite", "granodiorite", "monzon", "pegmatite", "porphyry", "potassium feldspar", "felsic to intermediate intrusive", "killarney", "murray"))
            return "granitic";
        if (L("rhyolit", "felsic")) return "felsicvolc";
        if (L("basalt", "metavolcanic", "flows", "dacitic", "andesitic", "komatiit", "volcanic")) return "maficvolc";
        if (L("gabbro", "diorite", "anorthosite", "norite", "sill", "dike", "amphibolite", "granophyre")) return "maficintr";
        if (L("limestone", "dolostone", "dolomite", "shale", "gypsum", "clay")) return "paleozoic";
        if (L("wacke", "sandstone", "snadstone", "argillite", "conglomerate", "siltstone", "arenite", "slate", "metasediment", "marble", "quartz", "carbonaceous", "sutton"))
            return "sediment";
        return "other";
    }

    // ---------- serving ----------
    sealed record Item(int I, Geometry G, Envelope E, string Json);
    sealed class Layer(List<Item> items, STRtree<Item> tree)
    {
        public List<Item> Items = items; public STRtree<Item> Tree = tree;
        public readonly System.Collections.Concurrent.ConcurrentDictionary<(int I, int Z), string> Coords = new();
    }
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Lazy<Task<Layer>>> Cache = new();

    static Task<Layer> LayerAsync(IServiceProvider sp, string key) => Cache.GetOrAdd(key, k => new Lazy<Task<Layer>>(async () =>
    {
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var items = new List<Item>();
        if (k == "bedrock")
            foreach (var b in await db.OgsBedrocks.AsNoTracking().ToListAsync())
                items.Add(new Item(b.Id, b.Shape!, b.Shape!.EnvelopeInternal, JsonSerializer.Serialize(new { id = b.Id, g = b.Group })));
        else if (k == "faults")
            foreach (var f in await db.OgsFaults.AsNoTracking().ToListAsync())
                items.Add(new Item(f.Id, f.Shape!, f.Shape!.EnvelopeInternal, JsonSerializer.Serialize(new { id = f.Id, t = f.Feature, l = f.Label })));
        else
        {
            var i = 0;
            foreach (var m in await db.MdiOccurrences.AsNoTracking().ToListAsync())
                items.Add(new Item(i++, m.Shape!, m.Shape!.EnvelopeInternal, JsonSerializer.Serialize(new
                {
                    id = m.MdiId, n = m.Name, s = m.Status, c = m.Primary, c2 = m.Secondary, tw = m.Township, link = m.InfoLink,
                    big = m.Status is "Producing Mine" or "Past Producing Mine" or "Deposit" or "Past Producing Mine (Low Tonnage)",
                })));
        }
        var tree = new STRtree<Item>();
        foreach (var it in items) tree.Insert(it.E, it);
        tree.Build();
        return new Layer(items, tree);
    })).Value;

    /// <summary>One layer's features in a box, as GeoJSON text: simplified to the zoom, tiny pieces left out, capped.</summary>
    static async Task<string> FeaturesAsync(IServiceProvider sp, string key, Envelope box, int z)
    {
        var layer = await LayerAsync(sp, key);
        z = Math.Clamp(z, 4, 14);
        var px = 360.0 / (256 * Math.Pow(2, z));            // degrees per pixel (longitude)
        var found = layer.Tree.Query(box);
        var sb = new StringBuilder("{\"type\":\"FeatureCollection\",\"features\":[");
        int n = 0, cap = key == "mdi" ? 6000 : 15000;
        foreach (var it in found)
        {
            if (key == "mdi")
            {
                if (z < 8 && !it.Json.Contains("\"big\":true")) continue;   // province scale: mines and deposits only
            }
            else if (Math.Max(it.E.Width, it.E.Height) < px * (key == "faults" ? 6 : 3)) continue;
            var coords = key == "mdi" ? Pt(it.G) : layer.Coords.GetOrAdd((it.I, z), _ => Coords(TopologyPreservingSimplifier.Simplify(it.G, z >= 13 ? 0 : px * 0.8)));
            if (coords.Length == 0) continue;
            if (n++ > 0) sb.Append(',');
            sb.Append("{\"type\":\"Feature\",\"properties\":").Append(it.Json).Append(",\"geometry\":").Append(coords).Append('}');
            if (n >= cap) break;
        }
        sb.Append("],\"capped\":").Append(n >= cap ? "true" : "false").Append('}');
        return sb.ToString();
    }

    static string Pt(Geometry g) => $"{{\"type\":\"Point\",\"coordinates\":[{F(g.Coordinate.X)},{F(g.Coordinate.Y)}]}}";
    internal static string F(double v) => Math.Round(v, 5).ToString(CultureInfo.InvariantCulture);
    internal static string Coords(Geometry g)
    {
        string Line(Coordinate[] cs) => "[" + string.Join(",", cs.Select(c => $"[{F(c.X)},{F(c.Y)}]")) + "]";
        string Poly(Polygon p) => "[" + string.Join(",", new[] { Line(p.Shell.Coordinates) }.Concat(p.Holes.Select(h => Line(h.Coordinates)))) + "]";
        var polys = Enumerable.Range(0, g.NumGeometries).Select(g.GetGeometryN).OfType<Polygon>().Where(p => !p.IsEmpty).ToList();
        if (polys.Count > 0) return $"{{\"type\":\"MultiPolygon\",\"coordinates\":[{string.Join(",", polys.Select(Poly))}]}}";
        var lines = Enumerable.Range(0, g.NumGeometries).Select(g.GetGeometryN).OfType<LineString>().Where(l => !l.IsEmpty).ToList();
        if (lines.Count > 0) return $"{{\"type\":\"MultiLineString\",\"coordinates\":[{string.Join(",", lines.Select(l => Line(l.Coordinates)))}]}}";
        return "";
    }

    /// <summary>Drill collars or assessment-file areas in a box, straight from SQL (too many to keep in memory). Only when zoomed in.</summary>
    static async Task<string> SqlFeaturesAsync(AppDbContext db, string key, Envelope box, int z)
    {
        var sb = new StringBuilder("{\"type\":\"FeatureCollection\",\"features\":[");
        int n = 0, cap = key == "drill" ? 8000 : 2500;
        double w = box.MinX, e = box.MaxX, so = box.MinY, no = box.MaxY;
        if (key == "drill" && z >= 10)
        {
            var rows = await db.DrillHoles.AsNoTracking().Where(d => d.Lon >= w && d.Lon <= e && d.Lat >= so && d.Lat <= no)
                .OrderByDescending(d => d.Year).Take(cap).Select(d => new { d.Id, d.Year, d.LengthM, d.Lat, d.Lon }).ToListAsync();
            foreach (var d in rows)
            {
                if (n++ > 0) sb.Append(',');
                sb.Append("{\"type\":\"Feature\",\"properties\":").Append(JsonSerializer.Serialize(new { id = d.Id, y = d.Year, m = d.LengthM }))
                  .Append(",\"geometry\":{\"type\":\"Point\",\"coordinates\":[").Append(F(d.Lon)).Append(',').Append(F(d.Lat)).Append("]}}");
            }
        }
        else if (key == "afri" && z >= 9)
        {
            var px = 360.0 / (256 * Math.Pow(2, z));
            double maxSpan = (e - w) * 1.5;   // leave out regional files far bigger than the view
            var rows = await db.AssessmentFiles.AsNoTracking()
                .Where(a => a.MinLon <= e && a.MaxLon >= w && a.MinLat <= no && a.MaxLat >= so && a.MaxLon - a.MinLon <= maxSpan)
                .OrderByDescending(a => a.YearTo).Take(cap).Select(a => new { a.Id, a.YearTo, a.WorkGroup, a.Shape }).ToListAsync();
            foreach (var a in rows)
            {
                if (a.Shape is null) continue;
                var c = Coords(TopologyPreservingSimplifier.Simplify(a.Shape, px * 0.8));
                if (c.Length == 0) continue;
                if (n++ > 0) sb.Append(',');
                sb.Append("{\"type\":\"Feature\",\"properties\":").Append(JsonSerializer.Serialize(new { id = a.Id, y = a.YearTo, g = a.WorkGroup }))
                  .Append(",\"geometry\":").Append(c).Append('}');
            }
        }
        sb.Append("],\"capped\":").Append(n >= cap ? "true" : "false").Append('}');
        return sb.ToString();
    }

    public static void Map(WebApplication app)
    {
        // /api/geo/{bedrock|faults|mdi}?bbox=w,s,e,n&z=6 – signed-in partners and up (the demo sits behind a sign-in)
        app.MapGet("/api/geo/{key}", async (string key, string? bbox, int? z, HttpContext h) =>
        {
            if (!Layers.Any(l => l.Key == key)) return Results.NotFound();
            var b = (bbox ?? "").Split(',').Select(v => double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : double.NaN).ToArray();
            if (b.Length != 4 || b.Any(double.IsNaN)) return Results.BadRequest("bbox=w,s,e,n");
            var env = new Envelope(Math.Max(b[0], -96), Math.Min(b[2], -73), Math.Max(b[1], 41), Math.Min(b[3], 57.5));
            if (key is "drill" or "afri")
            {
                h.Response.Headers.CacheControl = "private, max-age=600";
                return Results.Text(await SqlFeaturesAsync(h.RequestServices.GetRequiredService<AppDbContext>(), key, env, z ?? 6), "application/json");
            }
            var json = await FeaturesAsync(h.RequestServices, key, new Envelope(Math.Max(b[0], -96), Math.Min(b[2], -73), Math.Max(b[1], 41), Math.Min(b[3], 57.5)), z ?? 6);
            h.Response.Headers.CacheControl = "private, max-age=600";
            return Results.Text(json, "application/json");
        }).RequireAuthorization("DataRoom");

        // one bedrock polygon's full description (the click popup)
        app.MapGet("/api/geo/bedrock/{id:int}", async (int id, AppDbContext db) =>
            await db.OgsBedrocks.AsNoTracking().Where(x => x.Id == id)
                .Select(x => new { x.TypeAll, x.UnitName, x.RockType, x.Strat, x.Eon, x.Era, x.Period, x.Province }).FirstOrDefaultAsync() is { } r
                ? Results.Json(r) : Results.NotFound()).RequireAuthorization("DataRoom");

        app.MapGet("/api/geo/drill/{id:int}", async (int id, AppDbContext db) =>
            await db.DrillHoles.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id) is { } d
                ? Results.Json(new { d.Id, d.TechId, d.HoleType, d.CompanyHoleId, company = Who(d.Company), d.Property, d.Year, d.LengthM, d.Azimuth, d.Dip, d.Elements, d.Township, d.InfoLink })
                : Results.NotFound()).RequireAuthorization("DataRoom");
        app.MapGet("/api/geo/afri/{id:int}", async (int id, AppDbContext db) =>
            await db.AssessmentFiles.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id) is { } a
                ? Results.Json(new { a.TechId, a.SubmissionType, performedFor = Who(a.PerformedFor), a.Property, a.Township, a.YearFrom, a.YearTo, a.Commodities, a.WorkType, a.WorkGroup, a.InfoLink })
                : Results.NotFound()).RequireAuthorization("DataRoom");

        // where each layer came from (popups and the map's credits)
        app.MapGet("/api/geo/sources", async (AppDbContext db) =>
            Results.Json(await db.GeoSources.AsNoTracking().OrderBy(s => s.Id)
                .Select(s => new { s.Key, s.Name, s.Url, s.Publisher, s.Licence, retrieved = s.RetrievedUtc, s.Rows }).ToListAsync())).RequireAuthorization("DataRoom");
    }

    // ---------- the public service ----------
    /// <summary>Collars the province plotted away from the position its own report prints (Data/Seed/hole-positions.json: hole id, report,
    /// UTM and page, worked to lat/lon). Kirkland West's MG-04 holes in 42A01NE2068 sat about 780 m north-west of the report's UTM, so
    /// each showed twice beside the Richview copy (20000001779). Run after every drill import; returns the holes moved.</summary>
    public static async Task<int> FixHolePositionsAsync(AppDbContext db, string contentRoot, CancellationToken ct = default)
    {
        var p = Path.Combine(contentRoot, "Data", "Seed", "hole-positions.json");
        if (!File.Exists(p)) return 0;
        var moved = 0;
        foreach (var f in JsonNode.Parse(await File.ReadAllTextAsync(p, ct))!.AsArray())
        {
            int id = (int)f!["id"]!; string rep = (string)f["report"]!; double lat = (double)f["lat"]!, lon = (double)f["lon"]!;
            moved += await db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE DrillHoles SET Lat = {lat}, Lon = {lon}, Shape = geography::Point({lat}, {lon}, 4326) WHERE Id = {id} AND TechId = {rep}", ct);
        }
        return moved;
    }

    static async Task<List<(JsonObject Attr, Geometry? G)>> QueryAsync(int layer, string fields, double? offset, CancellationToken ct, bool geometry = true)
    {
        var all = new List<(JsonObject, Geometry?)>();
        for (int start = 0; ; )
        {
            var p = new Dictionary<string, string>
            {
                ["where"] = "1=1", ["outFields"] = fields, ["returnGeometry"] = geometry ? "true" : "false", ["outSR"] = "4326", ["geometryPrecision"] = "5",
                ["orderByFields"] = "OBJECTID", ["f"] = "json", ["resultOffset"] = start.ToString(CultureInfo.InvariantCulture), ["resultRecordCount"] = "1000",
            };
            if (offset is { } o) p["maxAllowableOffset"] = o.ToString(CultureInfo.InvariantCulture);
            JsonObject d = null!;
            for (int attempt = 1; ; attempt++)   // the LIO server sometimes answers 504 for a moment: three tries, 5 s apart
            {
                try
                {
                    using var res = await Http.PostAsync($"{Service}/{layer}/query", new FormUrlEncodedContent(p), ct);
                    res.EnsureSuccessStatusCode();
                    d = JsonNode.Parse(await res.Content.ReadAsStringAsync(ct))!.AsObject();
                    break;
                }
                catch (Exception) when (attempt < 3 && !ct.IsCancellationRequested) { await Task.Delay(5000, ct); }
            }
            if (d["error"] is { } err) throw new InvalidOperationException("GeologyOntario: " + err.ToJsonString());
            var feats = d["features"]?.AsArray() ?? [];
            foreach (var f in feats) all.Add((f!["attributes"]!.AsObject(), geometry ? ToGeometry(f["geometry"]) : null));
            if (feats.Count == 0 || d["exceededTransferLimit"]?.GetValue<bool>() != true) break;
            start += feats.Count;
        }
        return all;
    }

    static Geometry? ToGeometry(JsonNode? g)
    {
        if (g is null) return null;
        List<Coordinate[]> Parts(string k) => (g[k]?.AsArray() ?? []).Select(r => r!.AsArray().Select(pt => new Coordinate((double)pt![0]!, (double)pt[1]!)).ToArray()).ToList();
        if (g["rings"] is not null) return Mlas.PolygonFromRings(Parts("rings").Select(r => r.Select(c => new[] { c.X, c.Y }).ToList()).ToList());
        var paths = Parts("paths").Where(p => p.Length >= 2).ToList();
        if (paths.Count == 0) return null;
        Geometry line = paths.Count == 1 ? Gf.CreateLineString(paths[0]) : Gf.CreateMultiLineString(paths.Select(p => Gf.CreateLineString(p)).ToArray());
        line.SRID = 4326;
        return line;
    }

    static double? N(JsonObject a, string k) => a.TryGetPropertyValue(k, out var x) && x is not null && double.TryParse(x.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;

    /// <summary>True when a published "performed for" / company name reads as a business. Anything else is treated as a private person
    /// and not shown (project rule: never show private individuals' names), with a pointer to the province's record instead.</summary>
    public static bool IsCompany(string? name) => !string.IsNullOrWhiteSpace(name) && System.Text.RegularExpressions.Regex.IsMatch(name,
        @"\b(ltd|limited|inc|incorporated|corp|corporation|co|company|mines?|mining|minerals?|resources?|exploration|explorations|gold|metals?|ventures?|syndicate|ontario|canada|government|ogs|ministry|partners?|partnership|holdings?|group|enterprises?|development|developments|petroleum|oil|gas|nickel|copper|uranium|silver|diamonds?|plc|llc|sa|ag|gmbh|associates|consolidated|international|industries|trust)\b",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    /// <summary>The company part of a published name: "R Smith / Newfield Mines Ltd" gives "Newfield Mines Ltd", a person alone gives null.</summary>
    public static string? Firms(string? name)
    {
        if (name is null) return null;
        var parts = System.Text.RegularExpressions.Regex.Split(name, @"\s*[/,;]\s*").Where(IsCompany).ToList();
        return parts.Count == 0 ? null : string.Join(", ", parts);
    }
    internal static string? Who(string? name) => Firms(name) ?? (name is null ? null : "an individual (see the province's record)");

    static string? S(JsonObject a, string k, int max)
    {
        var v = a.TryGetPropertyValue(k, out var x) && x is not null ? x.ToString().Trim() : "";
        return v.Length == 0 ? null : v.Length <= max ? v : v[..max];
    }
}
