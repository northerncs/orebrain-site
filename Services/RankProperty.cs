using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;
using OreBrain.Data;

namespace OreBrain.Services;

/// <summary>
/// "Rank my property" (FIRST DRAFT, 2026-12-22, Graham): type claim numbers (or LEA- / PAT- / MLO- numbers) or a lat/long, get an evaluation report of that
/// ground from what is already in our tables, with every line's source. No AI and no cost per report. GET /api/rank?q=…&amp;r=km (page: /map/rank).
/// - Ground: the pieces' outlines from MLAS (asked live), or a circle of r km (default 1) round the point. Who holds it is asked live too (people never named).
/// - The rating is the best-graded mineral record on the ground (else within 1 km) on the grading table (Services/Grading.cs): its letter and its place
///   among every graded record in Ontario. Only the result and its reasons in words go out, never the weights (the method is Admin only).
/// - The heat map (Services/Prospect.cs) is added where the run reaches (since 2026-12-25 the Ontario part of the Abitibi belt; before, the Kirkland Lake–Larder Lake belt).
/// - Report facts come from PropertyFacts.ReportsAsync, so the property card's rules hold (test readings only in Development, held reports never).
/// Public data only: a client's own documents are never used here, so the report is the same whichever highlight set is on.
/// </summary>
public static partial class RankProperty
{
    const double NearKm = 1, AroundKm = 5, HoleNearKm = 1, MaxKm = 5;
    const int MaxPieces = 60;

    [GeneratedRegex(@"^\s*(-?\d{1,2}(?:\.\d+)?)\s*°?\s*([NS])?\s*[,;\s]\s*(-?\d{2,3}(?:\.\d+)?)\s*°?\s*([EW])?\s*$", RegexOptions.IgnoreCase)] private static partial Regex LatLon();
    [GeneratedRegex(@"\b(?:(LEA|PAT|MLO)[\s\-]?)?(\d{3,8})\b", RegexOptions.IgnoreCase)] private static partial Regex Tenure();

    /// <summary>"What the geology offers" letter: a geology-only reading that beats pct% of its family's graded records gets the letter of the record standing
    /// at that same share of Ontario's whole graded list (beats 40% → the record 60% of the way down). Same A-E bands as the graded list, so the two letters compare.</summary>
    internal static string GeoLetter(Dictionary<string, Grading.Place> places, double pct)
    {
        var ranked = places.Values.Where(p => p.Under is null).OrderBy(p => p.Rank).ToList();
        if (ranked.Count == 0) return "E";
        int at = Math.Clamp((int)Math.Ceiling((1 - pct / 100) * ranked.Count), 1, ranked.Count);
        return ranked[at - 1].Grade;
    }

    /// <summary>"48.15, -80.03", "48.15 N 80.03 W" or "48.15 80.03" (Ontario is west, so a plain longitude is taken as west).</summary>
    internal static (double Lat, double Lon)? ParsePoint(string q)
    {
        if (LatLon().Match(q) is not { Success: true } m) return null;
        double a = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), o = double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
        if (m.Groups[2].Value.Equals("S", StringComparison.OrdinalIgnoreCase)) a = -a;
        if (m.Groups[4].Value.Equals("E", StringComparison.OrdinalIgnoreCase)) o = Math.Abs(o); else o = -Math.Abs(o);
        return a is >= 41.5 and <= 57 && o is >= -95.5 and <= -74 ? (a, o) : null;
    }

    internal static List<string> ParseIds(string q) => Tenure().Matches(q)
        .Select(m => m.Groups[1].Success ? $"{m.Groups[1].Value.ToUpperInvariant()}-{m.Groups[2].Value}" : m.Groups[2].Value)
        .Distinct().Take(MaxPieces).ToList();

    static readonly GeometryFactory Gf = NetTopologySuite.NtsGeometryServices.Instance.CreateGeometryFactory(srid: 4326);

    static Geometry Circle(double lat, double lon, double km)
    {
        double dy = km / 111.2, dx = km / (111.32 * Math.Cos(lat * Math.PI / 180));
        var pts = Enumerable.Range(0, 65).Select(i => i == 64 ? 0 : i).Select(i => new Coordinate(lon + dx * Math.Cos(i * Math.PI / 32), lat + dy * Math.Sin(i * Math.PI / 32))).ToArray();
        return Mlas.Geographic(Gf.CreatePolygon(pts));
    }

    /// <summary>For Leaflet: each polygon a list of rings, each ring [lat, lon] pairs (5 decimals, about 1 m).</summary>
    static double[][][][] Rings(Geometry g) => Enumerable.Range(0, g.NumGeometries).Select(i => g.GetGeometryN(i)).OfType<Polygon>()
        .Select(p => new[] { p.Shell }.Concat(p.Holes).Select(r => r.Coordinates.Select(c => new[] { Math.Round(c.Y, 5), Math.Round(c.X, 5) }).ToArray()).ToArray()).ToArray();

    static double Ha(Geometry g) => g.Area * 110.57 * 111.32 * Math.Cos(g.EnvelopeInternal.Centre.Y * Math.PI / 180) * 100;
    static double Km(Geometry ground, double lat, double lon) { var p = Gf.CreatePoint(new Coordinate(lon, lat)); return ground.Contains(p) ? 0 : Mlas.Km(ground, p); }
    static Envelope Grow(Envelope e, double km)
    {
        var c = e.Copy(); c.ExpandBy(km / (111.32 * Math.Cos(e.Centre.Y * Math.PI / 180)), km / 111.2); return c;
    }

    // ---------- who may use it (2026-12-22, Graham: "do what you recommend") ----------
    // Admins always. Signed-in partners only once an Admin opens it on the page itself: the rating comes from the grading table, which is a first draft
    // nobody outside has reviewed. App_Data/rank-access.json holds the switch; every change is also kept in rank-access-history.jsonl.
    static IWebHostEnvironment? appEnv;
    static string AccessFile(IWebHostEnvironment env) => Path.Combine(env.ContentRootPath, "App_Data", "rank-access.json");
    public static bool OpenToPartners(IWebHostEnvironment env)
    {
        try { return File.Exists(AccessFile(env)) && JsonDocument.Parse(File.ReadAllText(AccessFile(env))).RootElement.GetProperty("open").GetBoolean(); }
        catch (Exception e) when (e is JsonException or IOException or KeyNotFoundException or InvalidOperationException) { return false; }
    }
    /// <summary>The switch as it is now, for _Layout (after Map has run).</summary>
    public static bool OpenNow => appEnv is not null && OpenToPartners(appEnv);
    public static bool Allowed(System.Security.Claims.ClaimsPrincipal u, IWebHostEnvironment env) =>
        u.IsInRole(Seeder.AdminRole) || u.IsInRole(Seeder.DataRoomRole) && OpenToPartners(env);
    static readonly object AccessGate = new();
    public static void SetOpen(IWebHostEnvironment env, bool open, string by)
    {
        lock (AccessGate)
        {
            var line = JsonSerializer.Serialize(new { open, by, at = DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) });
            File.WriteAllText(AccessFile(env), line);
            File.AppendAllText(Path.Combine(env.ContentRootPath, "App_Data", "rank-access-history.jsonl"), line + Environment.NewLine);
        }
    }

    public static void Map(WebApplication app)
    {
        appEnv = app.Environment;
        RankCriteria.Map(app);   // How the grade is worked out + find with your own weights (Services/RankCriteria.cs)
        Demo.Map(app);   // the public demo on Eby-Otto (Services/Demo.cs)
        FreeReport.Map(app);   // free report by email, the lead form (Services/FreeReport.cs)
        RankGeoGrid.Map(app);   // /api/geo/rankgeo: the geology letter per ~1 km square, for the Rank layer's geology switch on /map (ob-rank-link.js)
        AllReports.Map(app);   // a report for every property in Ontario, made ahead, and the chart of them all (Services/AllReports.cs, /map/ranks)
        // the switch itself: a form on /map/rank, Admins only
        app.MapPost("/map/rank/access", async (HttpContext h, IWebHostEnvironment env, Microsoft.AspNetCore.Antiforgery.IAntiforgery af) =>
        {
            if (!await af.IsRequestValidAsync(h)) return Results.BadRequest();
            var form = await h.Request.ReadFormAsync();
            SetOpen(env, form["open"] == "1", h.User.Identity?.Name ?? "?");
            return Results.Redirect("/map/rank");
        }).RequireAuthorization("Admin");
        app.MapGet("/api/rank", async (string? q, double? r, int? quick, AppDbContext db, IWebHostEnvironment env, HttpContext h, CancellationToken ct) =>
        {
            h.Response.Headers.CacheControl = "private, no-store";
            if (!Allowed(h.User, env)) return Results.Json(new { error = "Rank my property is open to Ore Brain's own team only for now." }, statusCode: 403);
            q = (q ?? "").Trim();
            if (q.Length is 0 or > 600) return Results.BadRequest(new { error = "Type one or more claim numbers, or a latitude and longitude." });
            var km = Math.Clamp(r ?? 1, 0.25, MaxKm);
            // the same question within 30 minutes gets the same report (MLAS takes 20-60 s); "made" in the report says when it was built
            // quick=1 (a lat/long only): the same report without the two MLAS questions (who holds it, township), drawn first while the full one is made (2026-12-24)
            // quick=2 = "lite", for the Rank card on /map only (ob-rank-link.js; 2026-12-25, Graham: "Make it lighter"): quick, and also leaves out what the card never
            // shows (the read results, the report map's work-area outlines), the heavy SQL steps that queue for memory when this PC is short of it
            var fast = quick is 1 or 2 && ParsePoint(q) is not null; var lite = fast && quick == 2;
            var key = Regex.Replace(q.ToUpperInvariant(), @"\s+", " ") + "|" + (ParsePoint(q) is null ? "" : km.ToString(CultureInfo.InvariantCulture)) + (lite ? "|lite" : fast ? "|quick" : "");
            foreach (var old in Cache.Where(c => c.Value.At < DateTime.UtcNow.AddMinutes(-30)).Select(c => c.Key).ToList()) Cache.TryRemove(old, out _);
            if (Cache.TryGetValue(key, out var hit)) return Results.Json(hit.Report);
            try
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var rep = await BuildAsync(q, km, db, env, app.Logger, ct, fast, lite);
                Took(fast, sw.Elapsed.TotalSeconds);
                Cache[key] = (DateTime.UtcNow, rep); return Results.Json(rep);
            }
            catch (BadInput e) { return Results.BadRequest(new { error = e.Message }); }
            catch (Exception e) when (e is HttpRequestException || e is InvalidOperationException && e.Message.StartsWith("MLAS")) { app.Logger.LogWarning(e, "Rank my property: MLAS"); return Results.Json(new { error = "The province's claims service (MLAS) didn't answer. Try again in a minute." }, statusCode: 502); }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested) { return Results.Json(new { error = "The province's claims service (MLAS) took too long. Try again in a minute." }, statusCode: 504); }
        }).RequireAuthorization("DataRoom");
        // how long reports have taken lately, for the page's progress bar (2026-12-24, Graham: "a status bar of the average time")
        app.MapGet("/api/rank/eta", (IWebHostEnvironment env, HttpContext h) =>
        {
            h.Response.Headers.CacheControl = "private, no-store";
            if (!Allowed(h.User, env)) return Results.StatusCode(403);
            return Results.Json(new { full = Average(false, 45), quick = Average(true, 8), n = Times[false].Count });
        }).RequireAuthorization("DataRoom");
    }

    // the last 20 build times of each kind (not cached answers), in memory: a restart starts again from the defaults
    static readonly Dictionary<bool, Queue<double>> Times = new() { [false] = new(), [true] = new() };
    static void Took(bool quick, double s) { lock (Times) { var t = Times[quick]; t.Enqueue(s); while (t.Count > 20) t.Dequeue(); } }
    static double Average(bool quick, double fallback) { lock (Times) { var t = Times[quick]; return t.Count == 0 ? fallback : Math.Round(t.Average(), 1); } }

    sealed class BadInput(string m) : Exception(m);

    /// <summary>A report for the public (the demo snapshot): read results under the live card's rule (checked only), whatever this PC's setting.
    /// PropertyFacts.CheckedOnly is a shared switch, so it is set only for the length of the build; a property card asked meanwhile is checked-only too.</summary>
    static readonly SemaphoreSlim PublicGate = new(1, 1);
    internal static async Task<object> BuildPublicAsync(string q, AppDbContext db, IWebHostEnvironment env, ILogger log, CancellationToken ct, double radiusKm = 1)
    {
        await PublicGate.WaitAsync(ct);
        var was = PropertyFacts.CheckedOnly;
        try { PropertyFacts.CheckedOnly = true; return await BuildAsync(q, Math.Clamp(radiusKm, 0.25, MaxKm), db, env, log, ct); }
        finally { PropertyFacts.CheckedOnly = was; PublicGate.Release(); }
    }
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (DateTime At, object Report)> Cache = new();

    static async Task<object> BuildAsync(string q, double radiusKm, AppDbContext db, IWebHostEnvironment env, ILogger log, CancellationToken ct, bool quick = false, bool lite = false)
    {
        // ---------- the ground ----------
        Geometry ground; string asked; List<string> missing = []; List<Holders.Live> pieces;
        if (ParsePoint(q) is { } pt)
        {
            ground = Circle(pt.Lat, pt.Lon, radiusKm);
            asked = $"{radiusKm.ToString("0.##", CultureInfo.InvariantCulture)} km round {pt.Lat:0.00000}, {pt.Lon:0.00000}";
            // what is held at the point itself, and how much of the circle is held at all
            pieces = quick ? [] : (await Holders.PiecesAsync("1=1", ground.EnvelopeInternal, true, ct, env)).Where(p => p.G is null || p.G.Intersects(ground)).ToList();
        }
        else
        {
            var ids = ParseIds(q);
            if (ids.Count == 0) throw new BadInput("That isn't a claim number or a latitude and longitude. Examples: 123456, LEA-108929, or 48.15, -80.03.");
            pieces = await Holders.PiecesAsync("TENURE_NUMBER_ID IN (" + string.Join(",", ids.Select(i => $"'{i}'")) + ")", null, true, ct, env);
            missing = ids.Where(i => !pieces.Any(p => p.Id.Equals(i, StringComparison.OrdinalIgnoreCase))).ToList();
            var shapes = pieces.Where(p => p.G is { IsEmpty: false }).Select(p => p.G!.IsValid ? p.G! : p.G!.Buffer(0)).ToList();
            if (shapes.Count == 0) throw new BadInput(missing.Count == 1 ? $"MLAS has no claim, lease, patent or licence numbered {missing[0]} today. It may have lapsed or been typed wrong."
                : $"MLAS has none of these numbers today: {string.Join(", ", missing)}.");
            ground = Mlas.Geographic(NetTopologySuite.Operation.Union.UnaryUnionOp.Union(shapes));
            asked = pieces.Count == 1 ? $"{pieces[0].Kind} {pieces[0].Id}" : $"{pieces.Count} pieces of tenure";
            if (ground.EnvelopeInternal.Width > 0.6 || ground.EnvelopeInternal.Height > 0.4)
                throw new BadInput("These pieces are too far apart for one report (more than about 40 km). Rank them in separate groups.");
        }
        var c0 = ground.EnvelopeInternal.Centre;
        // ---------- place ----------
        var town = quick ? null : (await Mlas.QueryAsync(14, "MNDM_NAME", "1=1", new Envelope(c0.X - 1e-5, c0.X + 1e-5, c0.Y - 1e-5, c0.Y + 1e-5), false, ct))
            .Select(t => Mlas.Title(Mlas.Str(t.Attr, "MNDM_NAME"))).FirstOrDefault();
        return await CoreAsync(ground, asked, q, ParsePoint(q) is null ? (double?)null : radiusKm, missing, pieces.Select(p => p.Row).ToList(), pieces.Where(p => p.G is not null).Select(p => (p.Id, p.G!)).ToList(), pieces.Count, town, quick, db, env, log, ct, lite: lite);
    }

    /// <summary>The report itself for a piece of ground (lon/lat, SRID 4326), once the tenure on it is known. Used by BuildAsync (typed numbers or a point, MLAS asked live)
    /// and by AllReports (every property in Ontario, from the stored outline and the claim search list: no MLAS).</summary>
    internal static async Task<object> CoreAsync(Geometry ground, string asked, string? q, double? radiusKm, List<string> missing, List<object> pieceRows, List<(string Id, Geometry G)> pieceShapes, int pieceCount,
        string? town, bool quick, AppDbContext db, IWebHostEnvironment env, ILogger log, CancellationToken ct, object? extra = null, bool lite = false)
    {
        var box = ground.EnvelopeInternal; var centre = box.Centre;
        var ha = Ha(ground);

        var lap = System.Diagnostics.Stopwatch.StartNew(); var laps = new List<(string What, double S)>();
        void Lap(string what) { laps.Add((what, lap.Elapsed.TotalSeconds)); lap.Restart(); }
        // ---------- mineral records (MDI) within 5 km, with their place on the grading table ----------
        var around = Grow(box, AroundKm);
        var mdi = (await db.MdiOccurrences.AsNoTracking().Where(m => m.Lat >= around.MinY && m.Lat <= around.MaxY && m.Lon >= around.MinX && m.Lon <= around.MaxX)
                .Select(m => new { m.MdiId, m.Name, m.Status, m.Class, m.Primary, m.Secondary, m.District, m.Township, m.Lat, m.Lon, m.InfoLink }).ToListAsync(ct))
            .Select(m => (M: m, Km: Km(ground, m.Lat, m.Lon))).Where(x => x.Km <= AroundKm).OrderBy(x => x.Km).ToList();
        var book = await Grading.LoadAsync(env);
        var places = book is null ? null : Grading.Places(book, Grading.Current(env).Table);
        var spots = book?.Spots.ToDictionary(s => s.Id) ?? [];
        object Rec((dynamic M, double Km) x)
        {
            string id = x.M.MdiId;
            var p = places?.GetValueOrDefault(id); var s = spots.GetValueOrDefault(id);
            return new
            {
                id, name = (string?)x.M.Name, status = (string?)x.M.Status, kind = (string?)x.M.Class, primary = (string?)x.M.Primary, secondary = (string?)x.M.Secondary,
                lat = (double)x.M.Lat, lon = (double)x.M.Lon, link = (string?)x.M.InfoLink, km = Math.Round(x.Km, 2), on = x.Km == 0,
                grade = p?.Grade, score = p?.Score, potential = p?.Potential, practical = p?.Practical, rank = p?.Rank, of = p?.Of, under = p?.Under,
                stop = s?.Stop, family = s?.Family, why = s is null ? null : s.Why.Where((w, i) => s.V[i] >= 0 && !string.IsNullOrWhiteSpace(w)).ToArray(),
                report = s?.Report, page = s?.Page,
            };
        }
        var records = mdi.Select(x => Rec(x)).ToList();
        var district = mdi.Select(x => x.M.District).FirstOrDefault(d => !string.IsNullOrEmpty(d));
        // no township from MLAS (the quick report, or MLAS slow): the nearest piece in our own claim search list within ~3 km, else the nearest MDI record's (2026-12-25, Graham: "1-5")
        if (string.IsNullOrEmpty(town))
        {
            double dy = 0.027, dx = 0.04;
            var near = await db.MlasClaims.AsNoTracking().Where(c => c.Township != null && c.Lat >= centre.Y - dy && c.Lat <= centre.Y + dy && c.Lon >= centre.X - dx && c.Lon <= centre.X + dx)
                .Select(c => new { c.Township, c.Lat, c.Lon }).Take(4000).ToListAsync(ct);
            town = near.OrderBy(c => Math.Pow(c.Lat - centre.Y, 2) + Math.Pow((c.Lon - centre.X) * 0.67, 2)).Select(c => c.Township).FirstOrDefault()
                ?? mdi.Where(x => x.Km <= 3).Select(x => (string?)x.M.Township).FirstOrDefault(t => !string.IsNullOrWhiteSpace(t));
            if (town is not null && town.Contains("Unsurveyed", StringComparison.OrdinalIgnoreCase)) town = null;
        }

        // the rating: the best place among graded records on the ground, else within 1 km
        var graded = mdi.Where(x => places?.ContainsKey(x.M.MdiId) == true).Select(x => (x, P: places![x.M.MdiId])).ToList();
        var lead = graded.Where(g => g.x.Km == 0).OrderBy(g => g.P.Rank).FirstOrDefault();
        var basis = "on";
        if (lead.P is null) { lead = graded.Where(g => g.x.Km <= NearKm).OrderBy(g => g.P.Rank).FirstOrDefault(); basis = "near"; }
        // geology alone, for every metal family: what the ground offers even where no showing is recorded
        Lap("mdi+grading");
        var geoRead = book is null ? [] : await Grading.GeologyAsync(db, env, book, ground, ct);
        // Two letters on every report (2026-12-24, Graham: "how can it get no grade at all???" → "one grade for what shows, and one for what could be"):
        // rating = what has been found (best graded record on the ground, else within 1 km; null = none yet), geoGrade = what the geology offers (every ground).
        object? rating = lead.P is null ? null : new
        {
            basis, grade = lead.P.Grade, score = lead.P.Score, potential = lead.P.Potential, practical = lead.P.Practical, rank = lead.P.Rank, of = lead.P.Of,
            top = Math.Max(0.1, Math.Round(100.0 * lead.P.Rank / lead.P.Of, 1)), record = Rec(lead.x), built = book!.BuiltUtc,
        };
        // with nothing found on or within 1 km: the nearest graded record out to 5 km, listed under "found" as the neighbourhood, never as this ground's letter
        var far = lead.P is not null ? default : graded.Where(g => g.x.Km > NearKm && g.x.Km <= AroundKm).OrderBy(g => g.x.Km).FirstOrDefault();
        object? farRec = far.P is null ? null : new { grade = far.P.Grade, km = Math.Round(far.x.Km, 1), top = Math.Max(0.1, Math.Round(100.0 * far.P.Rank / far.P.Of, 1)), record = Rec(far.x) };
        // geology letter = the letter held by the record at the same place on Ontario's graded list as the ground's best geology-only reading
        object? geoGrade = geoRead.FirstOrDefault() is { } gr0 && places is { Count: > 0 }
            ? new { grade = GeoLetter(places, gr0.Pct), top = Math.Max(1, Math.Round(100 - gr0.Pct)), family = gr0.Name, pct = gr0.Pct, of = gr0.Of, built = book!.BuiltUtc }
            : null;

        Lap("geology read");
        // ---------- bedrock and faults ----------
        var rocks = (await db.OgsBedrocks.AsNoTracking().Where(b => b.Shape != null && b.Shape.Intersects(ground))
                .Select(b => new { b.RockType, b.UnitName, b.Eon, b.Group, A = b.Shape!.Intersection(ground).Area }).ToListAsync(ct));
        var rockArea = rocks.Sum(x => x.A);
        var rockRows = rocks.GroupBy(x => (x.Group, Lead: (x.RockType ?? "").Split([',', ';', ':'])[0].Trim())).Select(g => new
        {
            group = g.Key.Group, name = Prospect.RockNames.GetValueOrDefault(g.Key.Group, g.Key.Group), rock = g.Key.Lead, eon = g.First().Eon,
            pct = rockArea <= 0 ? 0 : Math.Round(100 * g.Sum(x => x.A) / rockArea, 1),
        }).Where(x => x.pct >= 0.5).OrderByDescending(x => x.pct).Take(8).ToList();
        var faults = await db.OgsFaults.AsNoTracking().Where(f => f.Shape != null && f.Shape.IsWithinDistance(ground, 5000))
            .Select(f => new { f.Feature, f.Type, f.Label, M = f.Shape!.Distance(ground) }).ToListAsync(ct);
        var nearestFault = faults.OrderBy(f => f.M).FirstOrDefault();

        Lap("bedrock+faults");
        // ---------- drill holes on the ground and within 1 km ----------
        var hb = Grow(box, HoleNearKm);
        var holes = (await db.DrillHoles.AsNoTracking().Where(d => d.Lat >= hb.MinY && d.Lat <= hb.MaxY && d.Lon >= hb.MinX && d.Lon <= hb.MaxX)
                .Select(d => new { d.Id, d.Lat, d.Lon, d.Year, d.LengthM, d.Company, d.Elements, d.TechId, d.CompanyHoleId }).ToListAsync(ct))
            .Select(d => (D: d, Km: Km(ground, d.Lat, d.Lon))).Where(x => x.Km <= HoleNearKm).ToList();
        object HoleSum(IEnumerable<dynamic> hs)
        {
            var l = hs.ToList();
            return new
            {
                count = l.Count, first = l.Select(d => (int?)d.Year).Min(), last = l.Select(d => (int?)d.Year).Max(),
                metres = Math.Round(l.Sum(d => (double?)d.LengthM ?? 0)), deepest = l.Select(d => (double?)d.LengthM).Max() is { } dd ? Math.Round(dd) : (double?)null,
                since2000 = l.Count(d => (int?)d.Year >= 2000),
                firms = l.Select(d => PublicGeo.Firms((string?)d.Company)).Where(f => f is not null).GroupBy(f => f!).OrderByDescending(g => g.Count()).Take(4).Select(g => new { name = g.Key, holes = g.Count() }),
                metals = l.SelectMany(d => ((string?)d.Elements ?? "").Split([',', ';', '/'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    .GroupBy(e => e, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).Take(6).Select(g => new { name = g.Key, holes = g.Count() }),
            };
        }
        var onHoles = holes.Where(x => x.Km == 0).Select(x => (dynamic)x.D);
        var nearHoles = holes.Where(x => x.Km > 0).Select(x => (dynamic)x.D);
        var holeDots = holes.OrderBy(x => x.Km).Take(800).Select(x => new[] { Math.Round(x.D.Lat, 5), Math.Round(x.D.Lon, 5), x.Km == 0 ? 1 : 0, x.D.Year ?? 0 });
        // holes per year, on the ground and within 1 km (the report's timeline)
        var holeYears = holes.Where(x => x.D.Year is > 1800).GroupBy(x => x.D.Year!.Value).OrderBy(g => g.Key).Select(g => new[] { g.Key, g.Count(x => x.Km == 0), g.Count(x => x.Km > 0) });

        Lap("holes");
        // ---------- assessment work filed on it ----------
        var files = await db.AssessmentFiles.AsNoTracking().Where(a => a.Shape != null && a.Shape.Intersects(ground))
            .Select(a => new { a.TechId, a.YearFrom, a.YearTo, a.WorkGroup, a.WorkType, a.PerformedFor, a.InfoLink }).ToListAsync(ct);
        // "has Ore Brain read it" asked apart (2026-12-24): inside the spatial query as EXISTS it took 82 s on a cold, short-of-memory SQL Server and timed the report out
        var fileIds = files.Select(f => f.TechId).Distinct().ToList();
        var readIds = (await db.SourceDocs.AsNoTracking().Where(d => fileIds.Contains(d.TechId)).Select(d => d.TechId).Distinct().ToListAsync(ct)).ToHashSet();
        var fileYears = files.Select(f => f.YearTo ?? f.YearFrom).Where(y => y is > 1800).GroupBy(y => y!.Value).OrderBy(g => g.Key).Select(g => new[] { g.Key, g.Count() });
        // work-area outlines for the report map (simplified to ~30 m; the 80 newest). Asked apart, by TechId (indexed): putting Shape in the query above
        // made SQL Server time out (2026-12-24)
        var newest80 = files.OrderByDescending(f => f.YearTo ?? f.YearFrom ?? 0).Take(80).ToList();
        var ids80 = newest80.Take(lite ? 0 : 80).Select(f => f.TechId).ToList();   // lite: the card draws no work areas
        var shapes80 = (await db.AssessmentFiles.AsNoTracking().Where(a => ids80.Contains(a.TechId) && a.Shape != null).Select(a => new { a.TechId, a.Shape }).ToListAsync(ct))
            .GroupBy(a => a.TechId).ToDictionary(g => g.Key, g => g.First().Shape!);
        var areas = newest80.Where(f => shapes80.ContainsKey(f.TechId)).Select(f => new
        {
            id = f.TechId, year = f.YearTo ?? f.YearFrom, work = f.WorkGroup ?? f.WorkType, read = readIds.Contains(f.TechId),
            g = Rings(NetTopologySuite.Simplify.TopologyPreservingSimplifier.Simplify(shapes80[f.TechId], 0.0003)),
        }).ToList();
        var decades = files.Select(f => f.YearTo ?? f.YearFrom).Where(y => y is not null).GroupBy(y => y!.Value / 10 * 10).OrderBy(g => g.Key).Select(g => new { decade = g.Key, files = g.Count() });
        var work = files.SelectMany(f => (f.WorkGroup ?? "").Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .GroupBy(w => w, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).Take(8).Select(g => new { name = g.Key, files = g.Count() });
        var recent = files.OrderByDescending(f => f.YearTo ?? f.YearFrom ?? 0).Take(8)
            .Select(f => new { id = f.TechId, year = f.YearTo ?? f.YearFrom, work = f.WorkGroup ?? f.WorkType, forWho = PublicGeo.Firms(f.PerformedFor), link = f.InfoLink, read = readIds.Contains(f.TechId) });

        Lap("files");
        // ---------- what was read from those reports (the property card's rules) ----------
        var read = lite ? null : await PropertyFacts.ReportsAsync(ground, db, env, log);   // lite: the card shows no read results (the full report does)

        Lap("read results");
        // ---------- heat map, where the current run reaches ----------
        object? heat = null;
        if (await db.ProspectRuns.AsNoTracking().Where(x => x.Current).OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct) is { } run
            && box.MaxX >= run.West && box.MinX <= run.East && box.MaxY >= run.South && box.MinY <= run.North)
        {
            var half = run.CellM / 2000.0;   // a cell counts when its centre is on the ground, or within half a cell of it for small ground
            var gb = Grow(box, half);
            // by column and row, so the (RunId, Col, Row) index finds them: the Abitibi run has ~580,000 cells (2026-12-25)
            double cw = (run.East - run.West) / run.Cols, rh = (run.North - run.South) / run.Rows;
            int c0 = (int)Math.Floor((gb.MinX - run.West) / cw), c1 = (int)Math.Floor((gb.MaxX - run.West) / cw), r0 = (int)Math.Floor((run.North - gb.MaxY) / rh), r1 = (int)Math.Floor((run.North - gb.MinY) / rh);
            var cells = (await db.ProspectCells.AsNoTracking().Where(c => c.RunId == run.Id && c.Col >= c0 && c.Col <= c1 && c.Row >= r0 && c.Row <= r1)
                .Select(c => new { c.Lat, c.Lon, c.Pct, c.Why, c.Cls }).ToListAsync(ct)).Where(c => Km(ground, c.Lat, c.Lon) <= (ha < 50 ? half : 0)).ToList();
            if (cells.Count > 0)
            {
                var best = cells.MaxBy(c => c.Pct)!;
                heat = new
                {
                    area = run.Area, cellM = run.CellM, cells = cells.Count, best = Math.Round(best.Pct, 1), mean = Math.Round(cells.Average(c => c.Pct), 1),
                    top10 = Math.Round(100.0 * cells.Count(c => c.Pct >= 90) / cells.Count), top1 = cells.Count(c => c.Pct >= 99),
                    why = Prospect.WhyOf(run, best.Why, best.Cls), deposits = run.Deposits, check = run.Check, built = run.CreatedUtc,
                    // each square's centre and rank, for the report map and the small picture (colours as Prospect.Colour, in ob-rank.js)
                    squares = cells.Select(c => new[] { Math.Round(c.Lat, 5), Math.Round(c.Lon, 5), Math.Round(c.Pct, 1) }),
                };
            }
            else heat = new { area = run.Area, cells = 0 };
        }

        Lap("heat");
        // ---------- plain points for and against (facts only, each from a section below) ----------
        var plus = new List<string>(); var minus = new List<string>();
        var onRecs = mdi.Where(x => x.Km == 0).ToList();
        var known = onRecs.Where(x => x.M.Status is "Past Producing Mine" or "Past Producing Mine With Reserves" or "Deposit" or "Developed Prospect" or "Developed Prospect With Reserves").ToList();
        if (known.Count > 0) plus.Add($"{known.Count} past mine{(known.Count == 1 ? "" : "s")} or deposit{(known.Count == 1 ? "" : "s")} on the ground ({string.Join(", ", known.Take(3).Select(k => k.M.Name))})");
        else if (onRecs.Count > 0) plus.Add($"{onRecs.Count} recorded mineral showing{(onRecs.Count == 1 ? "" : "s")} on the ground");
        var campNear = mdi.Count(x => x.Km is > 0 and <= AroundKm && (x.M.Status ?? "").Contains("Producing"));
        if (campNear > 0) plus.Add($"{campNear} past or present mine{(campNear == 1 ? "" : "s")} within {AroundKm:0} km");
        if (mdi.Count(x => x.Km <= 2) == 0) minus.Add("No recorded mineral showing within 2 km");
        if (nearestFault is not null && nearestFault.M <= 500) plus.Add(nearestFault.M == 0 ? "A mapped fault crosses the ground" : $"A mapped fault {nearestFault.M:0} m away");
        else if (nearestFault is null) minus.Add("No mapped fault within 5 km");
        var green = rockRows.Where(x => x.group is "maficvolc" or "ultramafic" or "ironfm" or "felsicvolc").Sum(x => x.pct);
        if (green >= 25) plus.Add($"{green:0}% of the ground is volcanic or iron-formation rock (greenstone belt)");
        if (rockRows.Where(x => x.group is "granitic" or "gneiss" or "paleozoic" or "cobalt").Sum(x => x.pct) >= 75) minus.Add("Mostly granite, gneiss or younger cover rock, which hosts less of Ontario's metal");
        var hc = holes.Count(x => x.Km == 0);
        if (hc == 0 && onRecs.Count > 0) plus.Add("Showings on the ground but no drill hole on the public record there");
        else if (hc == 0) minus.Add("No drill hole on the public record on the ground");
        if (hc > 0 && ha > 0 && hc / (ha / 100) > 40) minus.Add($"Heavily drilled already ({hc:N0} holes, about {hc / (ha / 100):0} per km²)");
        if (lead.P is null && geoRead.FirstOrDefault() is { Pct: >= 75 } gr) plus.Add($"Geology alone ranks in the top {Math.Max(1, 100 - gr.Pct):0}% of Ontario's graded {gr.Name.ToLowerInvariant()} records");
        if (heat is not null && CellCount(heat) > 0) { var b = (double)((dynamic)heat).best; if (b >= 90) plus.Add($"Heat map: best square in the top {Math.Max(0.1, 100 - b):0.#}% of its belt"); else if (b < 50) minus.Add("Heat map: below the middle of its belt"); }
        static int CellCount(object o) => (int)((dynamic)o).cells;

        if (laps.Sum(l => l.S) > 20 || lite && laps.Sum(l => l.S) > 5) log.LogInformation("Rank report {Asked} ({Ha:N0} ha): {Laps}", asked, ha, string.Join(", ", laps.Select(l => $"{l.What} {l.S:0.0}s")));
        return new
        {
            asked, query = q, radiusKm, ha = Math.Round(ha, 1), lat = Math.Round(centre.Y, 5), lon = Math.Round(centre.X, 5),
            bbox = new[] { box.MinX, box.MinY, box.MaxX, box.MaxY }, outline = Rings(ground),
            township = town, district, missing, test = env.IsDevelopment(), made = DateTime.UtcNow, quick,
            tenure = new { read = DateTime.UtcNow, pieces = pieceRows.Take(400), count = pieceCount, outlines = pieceShapes.Take(400).Select(p => new { p.Id, g = Rings(p.G) }) }, unit = extra,
            rating, geoGrade, far = farRec, plus, minus,
            records = new { on = records.Count(r => ((dynamic)r).on), list = records.Take(60), count = records.Count, graded = book?.BuiltUtc },
            geology = new { rocks = rockRows, fault = nearestFault is null ? null : new { m = Math.Round(nearestFault.M), feature = nearestFault.Feature, type = nearestFault.Type, label = nearestFault.Label }, faults = faults.Count(f => f.M == 0),
                read = geoRead.Select(g => new { g.Family, name = g.Name, g.Score, g.Pct, g.Of, top = Math.Max(1, Math.Round(100 - g.Pct)), g.Lat, g.Lon, why = g.Why }) },
            drilling = new { on = HoleSum(onHoles), near = HoleSum(nearHoles), dots = holeDots, years = holeYears },
            work = new { files = files.Count, readCount = files.Count(f => readIds.Contains(f.TechId)), decades, kinds = work, recent, years = fileYears, areas,
                // every report touching the ground, by year, for the timeline's year lists (2026-12-24, Graham: "as many points hotlinked as you can")
                list = files.Where(f => (f.YearTo ?? f.YearFrom) is > 1800).OrderBy(f => f.YearTo ?? f.YearFrom).Select(f => new { id = f.TechId, year = f.YearTo ?? f.YearFrom, work = f.WorkGroup ?? f.WorkType, read = readIds.Contains(f.TechId) }) },
            read,
            heat,
            sources = await db.GeoSources.AsNoTracking().Select(s => new { s.Key, s.Name, s.Publisher, s.RetrievedUtc, s.Url }).ToListAsync(ct),
        };
    }
}
