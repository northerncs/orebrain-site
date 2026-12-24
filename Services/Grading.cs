using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;
using NetTopologySuite.Geometries.Prepared;
using NetTopologySuite.Index.Strtree;
using NetTopologySuite.IO;
using OreBrain.Data;

namespace OreBrain.Services;

/// <summary>
/// The grading table (FIRST DRAFT, 2026-12-20; idea from kirklandgold.com's target weights): every metal showing in Ontario's mineral inventory scored
/// out of 100 and given a letter. Data/Seed/grading-table.json holds the criteria, levels in words, standard weights, grade cut-offs and host-rock table.
/// Build measures each spot once (0 to 1 per criterion, with the reason) into App_Data/grading.json.gz. Weights are applied when the list is read, so
/// changing one needs no rebuild. Saved weights: App_Data/grading-weights.json; every save is also kept in grading-weights-history.jsonl.
/// Grade and width (Services/GradeWidth.cs) exists only where reports have been read: elsewhere its value is -1 (NotRead) and the line is left out of that
/// spot's total, so an unread spot is neither helped nor hurt.
/// Stops (reserve, park, conservation reserve, withdrawn and unheld) never change the score: they take the spot off the normal list.
/// Two scores: Potential (geology and evidence) and Practical (lines marked "score": "practical": room left, who holds the ground). The overall score uses both.
/// Look-back test (2026-12-21): each spot is also measured as of LookYear (Then), from drill holes and reports dated before it and from camps known by then.
/// Spots first drilled in or after LookYear that are now deposits or prospects are the "later discoveries"; Potential-as-of-then should rank them high.
/// Not graded: quarries, producing mines, and metals outside the five families. Admin only: the method is not for clients.
/// </summary>
public static class Grading
{
    const string Lio = "https://ws.lioservices.lrc.gov.on.ca/arcgis2/rest/services/LIO_OPEN_DATA/LIO_Open03/MapServer/";
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(3) };
    static readonly SemaphoreSlim Gate = new(1, 1);
    static readonly object SaveGate = new();
    static readonly GeometryFactory Gf = NetTopologySuite.NtsGeometryServices.Instance.CreateGeometryFactory(srid: 4326);
    static readonly JsonSerializerOptions Js = new(JsonSerializerDefaults.Web);
    public static readonly (string Key, string Name, string[] Metals)[] Families =
    [
        ("gold", "Gold", ["Gold"]), ("base", "Copper, zinc, lead (some with gold)", ["Copper", "Zinc", "Lead"]), ("nickel", "Nickel, platinum, palladium", ["Nickel", "Platinum", "Palladium"]),
        ("silver", "Silver, cobalt", ["Silver", "Cobalt"]), ("lithium", "Lithium, cesium, tantalum", ["Lithium", "Cesium", "Tantalum", "Rubidium"]),
    ];

    public sealed class Level { public string Letter { get; set; } = ""; public double From { get; set; } }
    public sealed class Criterion
    {
        public string Key { get; set; } = ""; public string Group { get; set; } = ""; public string Label { get; set; } = ""; public double Weight { get; set; }
        public string Score { get; set; } = "potential"; public string Why { get; set; } = ""; public string Levels { get; set; } = ""; public string Source { get; set; } = "";
    }
    public sealed class Gap { public string Label { get; set; } = ""; public string Why { get; set; } = ""; }
    public sealed class Table
    {
        public List<Level> Grades { get; set; } = []; public List<Criterion> Criteria { get; set; } = []; public List<Gap> Missing { get; set; } = [];
        public Dictionary<string, Dictionary<string, double>> Rocks { get; set; } = [];
    }
    public sealed class Spot
    {
        public string Id { get; set; } = ""; public string Name { get; set; } = ""; public string Status { get; set; } = ""; public string Metals { get; set; } = ""; public string Family { get; set; } = "";
        public string? Township { get; set; } public string? District { get; set; } public double Lat { get; set; } public double Lon { get; set; } public string? Link { get; set; }
        public double[] V { get; set; } = []; public string[] Why { get; set; } = []; public string Holder { get; set; } = ""; public string Land { get; set; } = "";   // held / open / private / closed / unchecked
        public string? Stop { get; set; } public string? Note { get; set; } public string? Report { get; set; } public int Page { get; set; } public int Part { get; set; } = 1;   // where the best gold interval is printed
        public double[]? Then { get; set; } public int? First { get; set; }   // measured as of the look-back year; year of the first dated drill hole within 500 m
    }
    public sealed class Book { public int LookYear { get; set; } public string Grades { get; set; } = ""; public DateTime BuiltUtc { get; set; } public DateTime HoldersUtc { get; set; } public string[] Keys { get; set; } = []; public List<Spot> Spots { get; set; } = []; }
    sealed class Saved { public DateTime SavedUtc { get; set; } public string By { get; set; } = ""; public Dictionary<string, double> Weights { get; set; } = []; }

    static string AppData(IWebHostEnvironment w, string f) => Path.Combine(w.ContentRootPath, "App_Data", f);

    // ---------- the table ----------
    public static Table Defaults(IWebHostEnvironment web) => JsonSerializer.Deserialize<Table>(File.ReadAllText(Path.Combine(web.ContentRootPath, "Data", "Seed", "grading-table.json")), Js)!;

    public static (Table Table, string? Saved) Current(IWebHostEnvironment web)
    {
        var t = Defaults(web); var f = AppData(web, "grading-weights.json");
        if (!File.Exists(f)) return (t, null);
        var s = JsonSerializer.Deserialize<Saved>(File.ReadAllText(f), Js)!;
        foreach (var c in t.Criteria) if (s.Weights.TryGetValue(c.Key, out var w)) c.Weight = w;
        return (t, $"{s.SavedUtc:yyyy-MM-dd HH:mm} UTC");
    }

    /// <summary>Null when saved, else what was wrong. Weights need not add to 100: a score is the share of the total.</summary>
    public static string? Save(IWebHostEnvironment web, Dictionary<string, double> weights, string by)
    {
        var keys = Defaults(web).Criteria.Select(c => c.Key).ToHashSet();
        if (!keys.SetEquals(weights.Keys)) return "some weights were missing.";
        if (weights.Values.Any(v => !double.IsFinite(v) || v < 0 || v > 100)) return "each weight must be between 0 and 100.";
        if (weights.Values.Sum() <= 0) return "at least one weight must be above 0.";
        lock (SaveGate)
        {
            var s = new Saved { SavedUtc = DateTime.UtcNow, By = by, Weights = weights };
            File.AppendAllText(AppData(web, "grading-weights-history.jsonl"), JsonSerializer.Serialize(s, Js) + Environment.NewLine);
            var f = AppData(web, "grading-weights.json");
            File.WriteAllText(f + ".new", JsonSerializer.Serialize(s, Js)); File.Move(f + ".new", f, true);
        }
        return null;
    }

    // ---------- measuring ----------
    static string? FamilyOf(string? primary)
    {
        var m = (primary ?? "").Split(',', StringSplitOptions.TrimEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
        bool Any(string fam) => Families.First(f => f.Key == fam).Metals.Any(m.Contains);
        return Any("lithium") ? "lithium" : m.Contains("Silver") && m.Contains("Cobalt") ? "silver" : Any("nickel") ? "nickel" : Any("base") ? "base" : Any("gold") ? "gold" : Any("silver") ? "silver" : null;
    }
    const double NotRead = -1;
    public const int LookYear = 2000;
    static double Steps(int n) => n == 0 ? 0 : n == 1 ? .4 : n < 5 ? .7 : 1;
    static string S(int n) => n == 1 ? "" : "s";
    const double Ky = 111.2;
    static double Kx(double lat) => 111.32 * Math.Cos(lat * Math.PI / 180);
    static double Km(double lat1, double lon1, double lat2, double lon2) { double x = (lon1 - lon2) * Kx((lat1 + lat2) / 2), y = (lat1 - lat2) * Ky; return Math.Sqrt(x * x + y * y); }
    static Envelope Box(double lat, double lon, double km) => new(lon - km / Kx(lat), lon + km / Kx(lat), lat - km / Ky, lat + km / Ky);

    /// <summary>Km from a point to a shape's lines (a polygon counts by its edges, so a point inside is not at zero).</summary>
    static double LineKm(Geometry g, double lat, double lon)
    {
        if (g is GeometryCollection gc) return gc.Geometries.Select(x => LineKm(x, lat, lon)).DefaultIfEmpty(99).Min();
        if (g is Polygon p) return p.InteriorRings.Append(p.ExteriorRing).Min(r => LineKm(r, lat, lon));
        if (g is not LineString l) return 99;
        double best = double.MaxValue, kx = Kx(lat); var s = l.CoordinateSequence;
        for (int i = 1; i < s.Count; i++)
        {
            double ax = (s.GetX(i - 1) - lon) * kx, ay = (s.GetY(i - 1) - lat) * Ky, dx = (s.GetX(i) - lon) * kx - ax, dy = (s.GetY(i) - lat) * Ky - ay, len = dx * dx + dy * dy;
            double t = len == 0 ? 0 : Math.Clamp(-(ax * dx + ay * dy) / len, 0, 1), x = ax + t * dx, y = ay + t * dy;
            best = Math.Min(best, x * x + y * y);
        }
        return Math.Sqrt(best);
    }

    public static async Task<string> BuildAsync(AppDbContext db, IWebHostEnvironment web, CancellationToken ct = default)
    {
        await Gate.WaitAsync(ct);
        try
        {
            var t0 = DateTime.UtcNow; var table = Defaults(web);
            var holderFile = AppData(web, "claim-holders.json.gz");
            if (!File.Exists(holderFile)) throw new InvalidOperationException("build the holder map first.");

            var mdi = (await db.MdiOccurrences.AsNoTracking().Select(m => new { m.MdiId, m.Name, m.Status, m.Primary, m.Township, m.District, m.Lat, m.Lon, m.InfoLink }).ToListAsync(ct))
                .Select(m => (M: m, Fam: FamilyOf(m.Primary))).Where(x => x.Fam is not null && !(x.M.Status ?? "").Contains("Quarry") && x.M.Lat > 40 && x.M.Lon < -70).ToList();
            var mdiTree = new STRtree<(string Id, string Fam, string Status, double Lat, double Lon)>();
            foreach (var (m, fam) in mdi) mdiTree.Insert(new Envelope(new Coordinate(m.Lon, m.Lat)), (m.MdiId, fam!, m.Status ?? "", m.Lat, m.Lon));

            var rock = new STRtree<(IPreparedGeometry P, Geometry G, string Grp)>();
            foreach (var b in await db.OgsBedrocks.AsNoTracking().Select(x => new { x.Shape, x.Group, x.Strat }).ToListAsync(ct))
                if (b.Shape is { IsEmpty: false } g) rock.Insert(g.EnvelopeInternal, (PreparedGeometryFactory.Prepare(g), g, b.Group == "sediment" && b.Strat?.Contains("Cobalt Group", StringComparison.OrdinalIgnoreCase) == true ? "cobalt" : b.Group ?? "other"));
            // (Cobalt Group cover is its own class: the same rule as Prospect.RockClass, keep the two alike)
            var fault = new STRtree<Geometry>();
            foreach (var g in await db.OgsFaults.AsNoTracking().Select(x => x.Shape).ToListAsync(ct)) if (g is { IsEmpty: false }) fault.Insert(g.EnvelopeInternal, g);
            var holes = new STRtree<(double Lat, double Lon, double? Len, string El, int? Year)>();
            foreach (var d in await db.DrillHoles.AsNoTracking().Where(d => d.HoleType == null || !d.HoleType.StartsWith("Overburden")).Select(d => new { d.Lat, d.Lon, d.LengthM, d.Elements, d.Year }).ToListAsync(ct))
                holes.Insert(new Envelope(new Coordinate(d.Lon, d.Lat)), (d.Lat, d.Lon, d.LengthM, d.Elements ?? "", d.Year is > 1900 and < 2100 ? d.Year : null));
            var files = new STRtree<(IPreparedGeometry P, string Work, int? Year, string Id)>();
            foreach (var a in await db.AssessmentFiles.AsNoTracking().Where(a => a.MaxLon - a.MinLon < 0.5).Select(a => new { a.Shape, a.WorkGroup, Year = a.YearTo ?? a.YearFrom, a.TechId }).ToListAsync(ct))
                if (a.Shape is { IsEmpty: false } g) files.Insert(g.EnvelopeInternal, (PreparedGeometryFactory.Prepare(g.IsValid ? g : g.Buffer(0)), a.WorkGroup ?? "", a.Year, a.TechId ?? ""));

            // three lines from public data made by Tools/Grading/grading_extras.py (2026-12-24); a missing file leaves its line out of every score
            T? Seed<T>(string f) { var p = Path.Combine(web.ContentRootPath, "Data", "Seed", f); return File.Exists(p) ? JsonSerializer.Deserialize<T>(File.ReadAllText(p)) : default; }
            var altered = Seed<Dictionary<string, string[]>>("grading-alteration.json");   // report -> alteration kinds named (every report with a text layer)
            var gravity = new STRtree<(double Lat, double Lon)>(); var gravPts = Seed<double[][]>("grading-gravity.json");
            foreach (var x in gravPts ?? []) gravity.Insert(new Envelope(new Coordinate(x[0], x[1])), (x[1], x[0]));
            var lake = new STRtree<(double Lat, double Lon, double Pct)>(); var lakePts = Seed<double[][]>("grading-lake-gold.json");
            foreach (var x in lakePts ?? []) lake.Insert(new Envelope(new Coordinate(x[0], x[1])), (x[1], x[0], x[2]));

            var held = new STRtree<(IPreparedGeometry P, string Name, string Type, int Pieces)>(); DateTime holdersUtc;
            await using (var f = File.OpenRead(holderFile))
            await using (var z = new GZipStream(f, CompressionMode.Decompress))
            {
                var b = (await JsonSerializer.DeserializeAsync<Holders.Book>(z, cancellationToken: ct))!; holdersUtc = b.BuiltUtc;
                var rd = new WKBReader(NetTopologySuite.NtsGeometryServices.Instance);
                foreach (var h in b.Holders)
                    foreach (var k in h.Blocks) { var g = rd.Read(k.Wkb); held.Insert(g.EnvelopeInternal, (PreparedGeometryFactory.Prepare(g), h.Name, h.Type, h.Pieces.Values.Sum())); }
            }

            var (cores, coreNote) = await GradeWidth.ReadAsync(db, web, ct);
            var coreTree = new STRtree<GradeWidth.Hole>();
            foreach (var h in cores) coreTree.Insert(new Envelope(new Coordinate(h.Lon, h.Lat)), h);

            // ground nobody can have, read fresh from the province
            var stops = new STRtree<(IPreparedGeometry P, string Kind, string Text)>(); int nStops = 0;
            void Stop(Geometry? g, string kind, string text) { if (g is null || g.IsEmpty) return; stops.Insert(g.EnvelopeInternal, (PreparedGeometryFactory.Prepare(g), kind, text)); nStops++; }
            foreach (var (layer, field, kind, words) in new[] { (12, "OFFICIAL_NAME", "reserve", "First Nation reserve"), (4, "PROTECTED_AREA_NAME_ENG", "park", "Provincial park"), (2, "PROTECTED_AREA_NAME_ENG", "park", "Conservation reserve") })
            {
                var got = await LioAsync(layer, field, ct);
                if (got.Count < 100) throw new InvalidOperationException($"the province's {words} layer answered with only {got.Count} areas; the old grades were kept.");
                foreach (var (name, g) in got) Stop(g, kind, $"{words}: {name}");
            }
            var gone = await Mlas.QueryAsync(11, "ALIENATION_CLASS", "ALIENATION_CLASS IN ('Wsm','Wm','Nfp')", null, true, ct);
            if (gone.Count < 1000) throw new InvalidOperationException("the province's withdrawn-land layer answered with too little; the old grades were kept.");
            foreach (var (_, rings) in gone) Stop(Mlas.PolygonFromRings(rings), "withdrawn", "Withdrawn from staking");

            // when each record was first drilled: a deposit first drilled after the look-back year was not known as one then
            int? FirstHole(double la, double lo) => holes.Query(Box(la, lo, .5)).Where(d => d.Year is not null && Km(la, lo, d.Lat, d.Lon) <= .5).Select(d => d.Year).Min();
            var first = mdi.ToDictionary(x => x.M.MdiId, x => FirstHole(x.M.Lat, x.M.Lon));
            bool KnownThen(string id, string status) => status.StartsWith("Past Producing") || status == "Producing Mine" || first.GetValueOrDefault(id) is not { } y || y < LookYear;   // never drilled: no sign it is new

            var spots = new List<Spot>();
            foreach (var (m, fam) in mdi.Where(x => x.M.Status != "Producing Mine"))
            {
                ct.ThrowIfCancellationRequested();
                double lat = m.Lat, lon = m.Lon; var pt = Gf.CreatePoint(new Coordinate(lon, lat)); var here = pt.EnvelopeInternal; var metals = Families.First(f => f.Key == fam).Metals;
                var v = new Dictionary<string, (double V, string Why)>();

                var near = mdiTree.Query(Box(lat, lon, 10)).Where(x => x.Fam == fam && x.Id != m.MdiId).Select(x => (x.Id, x.Status, Km: Km(lat, lon, x.Lat, x.Lon))).Where(x => x.Km <= 10).ToList();
                int camp = near.Count(x => x.Km > 1 && x.Status is ("Producing Mine" or "Past Producing Mine" or "Deposit")), other = near.Count(x => x.Km is >= .25 and <= 2);
                v["camp"] = (Steps(camp), camp == 0 ? "No mine or deposit of this kind 1 to 10 km away" : $"{camp} mine{S(camp)} or deposit{S(camp)} of this kind 1 to 10 km away");
                v["stage"] = (m.Status switch { "Deposit" => 1, "Past Producing Mine" => .9, "Past Producing Mine (Low Tonnage)" => .75, "Prospect" => .6, "Occurrence" => .3, _ => .1 }, $"Listed by the province as: {m.Status}");
                v["cluster"] = (Steps(other), other == 0 ? "No other showing of this kind within 2 km" : $"{other} other showing{S(other)} of this kind within 2 km");

                var at = rock.Query(here).FirstOrDefault(x => x.P.Intersects(pt));
                v["rock"] = at.Grp is null ? (0, "No bedrock mapped here") : (table.Rocks[fam!].GetValueOrDefault(at.Grp, .3), Prospect.RockNames.GetValueOrDefault(at.Grp, at.Grp));
                double fk = fault.Query(Box(lat, lon, 2)).Select(g => LineKm(g, lat, lon)).DefaultIfEmpty(99).Min(), ck = at.G is null ? 99 : LineKm(at.G, lat, lon);
                v["fault"] = (fk < .5 ? 1 : fk < 1 ? .7 : fk < 2 ? .4 : 0, fk < 2 ? $"{fk:0.0} km from a mapped fault" : "No mapped fault within 2 km");
                v["contact"] = (ck < .25 ? 1 : ck < .75 ? .5 : 0, ck < .75 ? $"{ck * 1000:0} m from a rock contact" : "No rock contact within 750 m");
                double gk = gravity.Query(Box(lat, lon, 3)).Select(x => Km(lat, lon, x.Lat, x.Lon)).DefaultIfEmpty(99).Min();
                v["gravity"] = fam != "gold" ? (NotRead, "Only judged for gold so far") : gravPts is null ? (NotRead, "Gravity data not loaded")
                    : (gk < 1 ? 1 : gk < 3 ? .5 : 0, gk < 3 ? $"{gk:0.0} km from the edge of a dense rock body (gravity)" : "No gravity edge within 3 km");

                var dh = holes.Query(Box(lat, lon, .5)).Where(d => Km(lat, lon, d.Lat, d.Lon) <= .5).ToList();
                int named = dh.Count(d => metals.Any(n => d.El.Contains(n, StringComparison.OrdinalIgnoreCase)));
                v["drillmetal"] = (named == 0 ? 0 : named < 5 ? .6 : 1, dh.Count == 0 ? "No drill hole on record within 500 m" : $"{named} of {dh.Count} hole{S(dh.Count)} within 500 m name this metal");
                double deep = dh.Where(d => d.Len is > 0 and < 5000).Select(d => d.Len!.Value).DefaultIfEmpty(0).Max();
                v["room"] = dh.Count == 0 ? (.6, "No drill hole on record within 500 m") : deep == 0 ? (.6, "Drilled, but no hole length is on record")
                    : (deep < 150 ? 1 : deep < 300 ? .8 : deep < 600 ? .4 : .1, $"Longest hole within 500 m is {deep:0} m");
                // a real past mine was worked to depths the hole records do not show
                if (m.Status == "Past Producing Mine" && v["room"].V > .4) v["room"] = (.4, $"{v["room"].Why}, but it was mined and the depth of the workings is not in our records");
                var core = fam == "gold" ? coreTree.Query(Box(lat, lon, .5)).Where(h => Km(lat, lon, h.Lat, h.Lon) <= .5).OrderByDescending(h => h.Gm).ToList() : [];
                var hit = core.FirstOrDefault();
                // a miss counts only once three holes have been read; a hit counts from the first
                v["grade"] = fam != "gold" ? (NotRead, "Only gold has been worked out so far") : hit is null ? (NotRead, "No drill results read here yet") : hit.Gm < 1 && core.Count < 3 ? (NotRead, $"Only {core.Count} hole{S(core.Count)} read here so far, nothing of note")
                    : (hit.Gm >= 50 ? 1 : hit.Gm >= 20 ? .8 : hit.Gm >= 10 ? .6 : hit.Gm >= 5 ? .4 : hit.Gm >= 1 ? .2 : 0,
                       string.Create(CultureInfo.InvariantCulture, $"Best of {core.Count} hole{S(core.Count)} read: {hit.Gpt:0.##} g/t gold over {hit.To - hit.From:0.0#} m along hole {hit.Name}, from {hit.From:0.0#} m ({hit.Gm:0.#} gram-metres{(hit.WasCut ? ", high samples cut to 31.1 g/t" : "")}). {(hit.TopChecked ? $"AI-read; its top sample checked by eye on page {hit.Page}{(hit.Part > 1 ? $" of part {hit.Part}" : "")}" : "AI-read, not checked by a person")}"));
                var cover = files.Query(here).Where(x => x.P.Intersects(pt)).ToList(); var work = cover.Select(x => x.Work).ToList();
                double Kinds(IEnumerable<string> ws) => new[] { "Geology", "Geochemistry", "Geophysics", "Drilling" }.Count(k => ws.Any(w => w.Contains(k))) / 4.0;
                var kinds = new[] { "Geology", "Geochemistry", "Geophysics", "Drilling" }.Where(k => work.Any(w => w.Contains(k))).Select(k => k.ToLowerInvariant()).ToList();
                v["surveys"] = (kinds.Count / 4.0, work.Count == 0 ? "No assessment report covers the spot" : $"{work.Count} report{S(work.Count)} on file: {(kinds.Count == 0 ? "other work only" : string.Join(", ", kinds))}");
                // alteration words in reports whose work area is within 1 km (only reports with a text layer count as "on file")
                var texts = altered is null ? [] : files.Query(Box(lat, lon, 1)).Where(x => altered.ContainsKey(x.Id) && (x.P.Intersects(pt) || LineKm(x.P.Geometry, lat, lon) <= 1)).DistinctBy(x => x.Id).ToList();
                (double V, string Why) Altered(IEnumerable<(IPreparedGeometry P, string Work, int? Year, string Id)> rs)
                {
                    var l = rs.ToList(); if (l.Count == 0) return (NotRead, "No report with text within 1 km");
                    var k = l.SelectMany(x => altered![x.Id]).Distinct().OrderBy(x => x).ToList();
                    return (k.Count switch { >= 5 => 1, 4 => .8, 3 => .6, 2 => .35, 1 => .15, _ => 0 }, k.Count == 0 ? $"{l.Count} report{S(l.Count)} within 1 km, none naming gold-type alteration" : $"{l.Count} report{S(l.Count)} within 1 km name {string.Join(", ", k)} alteration");
                }
                // recent work: drilling, geochemistry or geophysics filed within 2 km in the 5 years before the grading (as of LookYear: LookYear-5 to LookYear-1)
                var busy = files.Query(Box(lat, lon, 2)).Where(x => x.Year is not null && (x.Work.Contains("rilling") || x.Work.Contains("eochem") || x.Work.Contains("eophys")) && (x.P.Intersects(pt) || LineKm(x.P.Geometry, lat, lon) <= 2)).DistinctBy(x => x.Id).ToList();
                (double V, string Why) Recent(int from, int to)
                {
                    int n = busy.Count(x => x.Year >= from && x.Year <= to);
                    return (n >= 5 ? 1 : n >= 2 ? .6 : n == 1 ? .3 : 0, n == 0 ? $"No drilling, geochemistry or geophysics filed within 2 km in {from}-{to}" : $"{n} report{S(n)} with drilling, geochemistry or geophysics within 2 km in {from}-{to}");
                }
                v["recentwork"] = Recent(DateTime.UtcNow.Year - 5, DateTime.UtcNow.Year);
                v["alteration"] = fam != "gold" ? (NotRead, "Only judged for gold so far") : altered is null ? (NotRead, "Report word search not loaded") : Altered(texts);
                var best = lake.Query(Box(lat, lon, 3)).Where(x => Km(lat, lon, x.Lat, x.Lon) <= 3).Select(x => x.Pct).DefaultIfEmpty(-1).Max();
                v["lakegold"] = fam != "gold" ? (NotRead, "Only judged for gold so far") : best < 0 ? (NotRead, "No lake-sediment or till sample within 3 km")
                    : (best >= .98 ? 1 : best >= .95 ? .7 : best >= .90 ? .4 : 0, $"Best lake-sediment or till gold within 3 km is in the top {Math.Max(1, Math.Ceiling((1 - best) * 100)):0}% of its survey method");

                // the same spot as it stood before the look-back year: only holes and reports dated before it, only camps known by then
                var then = v.ToDictionary(x => x.Key, x => x.Value.V);
                var old = dh.Where(d => d.Year < LookYear).ToList(); int oldNamed = old.Count(d => metals.Any(n => d.El.Contains(n, StringComparison.OrdinalIgnoreCase)));
                double oldDeep = old.Where(d => d.Len is > 0 and < 5000).Select(d => d.Len!.Value).DefaultIfEmpty(0).Max();
                then["camp"] = Steps(near.Count(x => x.Km > 1 && x.Status is ("Producing Mine" or "Past Producing Mine" or "Deposit") && KnownThen(x.Id, x.Status)));
                then["drillmetal"] = oldNamed == 0 ? 0 : oldNamed < 5 ? .6 : 1;
                then["room"] = old.Count == 0 || oldDeep == 0 ? .6 : oldDeep < 150 ? 1 : oldDeep < 300 ? .8 : oldDeep < 600 ? .4 : .1;
                then["surveys"] = Kinds(cover.Where(x => x.Year < LookYear).Select(x => x.Work));
                then["recentwork"] = Recent(LookYear - 5, LookYear - 1).V;
                if (fam == "gold" && altered is not null) then["alteration"] = Altered(texts.Where(x => x.Year < LookYear)).V;
                then["stage"] = then["grade"] = then["gettable"] = NotRead;   // the answer, too few reports, and today's title

                var who = held.Query(here).Where(x => x.P.Intersects(pt)).Select(x => (x.Name, x.Type, x.Pieces)).Distinct().OrderByDescending(x => x.Pieces).ToList();
                // the private holders are one lump in the holder file, so a company in an overlap decides the points
                var firm = who.FirstOrDefault(x => x.Type != "private");
                v["gettable"] = who.Count == 0 ? (0, "") /* set by the land check below */ : firm.Name is null ? (.7, "Held by a private person")
                    : (firm.Pieces <= 100 ? .8 : firm.Pieces <= 300 ? .5 : .2, $"{firm.Name} holds {firm.Pieces:N0} piece{S(firm.Pieces)} in Ontario");
                var st = stops.Query(here).Where(x => x.P.Intersects(pt)).ToList();
                var hard = st.Where(x => x.Kind is "reserve" or "park" || who.Count == 0).Select(x => x.Text).Distinct().ToList();
                spots.Add(new Spot
                {
                    Id = m.MdiId, Name = m.Name ?? m.MdiId, Status = m.Status ?? "", Metals = m.Primary ?? "", Family = fam!, Township = m.Township, District = m.District, Lat = Math.Round(lat, 5), Lon = Math.Round(lon, 5), Link = m.InfoLink,
                    Report = v["grade"].V >= 0 ? hit?.Report : null, Page = hit?.Page ?? 0, Part = hit?.Part ?? 1,
                    V = table.Criteria.Select(c => v[c.Key].V).ToArray(), Then = table.Criteria.Select(c => then[c.Key]).ToArray(), First = dh.Where(d => d.Year is not null).Select(d => d.Year).Min(), Why = table.Criteria.Select(c => v[c.Key].Why).ToArray(),
                    Holder = who.Count == 0 ? "" : string.Join(" and ", who.Select(x => x.Type == "private" ? "a private person" : x.Name).Distinct()), Land = who.Count == 0 ? "unchecked" : "held",
                    Stop = hard.Count == 0 ? null : string.Join("; ", hard), Note = who.Count > 0 && st.Any(x => x.Kind == "withdrawn") ? "Held, but the land here is withdrawn from new staking"
                        : who.Count == 0 && held.Query(Box(lat, lon, .3)).Where(x => LineKm(x.P.Geometry, lat, lon) <= .3).Select(x => x.Type == "private" ? "a private person" : x.Name).Distinct().ToList() is { Count: > 0 } by
                        ? $"Title within 300 m is held by {string.Join(" and ", by)} (the province's point can be off by that much)" : null,
                });
            }

            // No holder is not the same as free: ask the province's staking grid (layer 0) and private-land layer (20) at each such spot
            int gi = table.Criteria.FindIndex(c => c.Key == "gettable"); var today = t0.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            await Parallel.ForEachAsync(spots.Where(s => s.Land == "unchecked"), new ParallelOptions { MaxDegreeOfParallelism = 6, CancellationToken = ct }, async (s, c) =>
            {
                var tiny = Box(s.Lat, s.Lon, .001); string holder; double pts;
                try
                {
                    var land = (await Mlas.QueryAsync(20, "DISPOSITION_LEGAL_RIGHT_DESC", "1=1", tiny, false, c)).Select(x => Mlas.Str(x.Attr, "DISPOSITION_LEGAL_RIGHT_DESC")).ToList();
                    var cells = await Mlas.QueryAsync(0, "CELL_STATUS_CODE,CELL_REOPENING_DATE", "1=1", tiny, false, c);
                    (s.Land, holder, pts) = land.Contains("MSR") ? ("private", "Private land with its mining rights, owner not in our data", .4)
                        : s.Stop is null && cells.Any(x => Mlas.Str(x.Attr, "CELL_STATUS_CODE") == "A" && string.CompareOrdinal(Mlas.Date(x.Attr, "CELL_REOPENING_DATE") ?? "", today) <= 0) ? ("open", "Open to stake", 1.0)
                        : ("closed", "Not open to stake, no holder on our map", .2);
                }
                catch (Exception) when (!c.IsCancellationRequested) { holder = "No holder on our map, land status not checked"; pts = .2; }
                s.Holder = holder; s.V[gi] = pts; s.Why[gi] = holder;
            });
            int blind = spots.Count(s => s.Land == "unchecked");
            if (spots.Count < 1000) throw new InvalidOperationException("too few showings were found; the old grades were kept.");
            var book = new Book { LookYear = LookYear, BuiltUtc = DateTime.UtcNow, HoldersUtc = holdersUtc, Grades = coreNote, Keys = table.Criteria.Select(c => c.Key).ToArray(), Spots = spots };
            var path = AppData(web, "grading.json.gz");
            await using (var f = File.Create(path + ".new"))
            await using (var z = new GZipStream(f, CompressionLevel.Optimal)) await JsonSerializer.SerializeAsync(z, book, cancellationToken: ct);
            File.Move(path + ".new", path, true);
            return $"Graded {spots.Count:N0} spots in {(DateTime.UtcNow - t0).TotalSeconds:N0} s; {nStops:N0} closed areas checked, {spots.Count(s => s.Stop is not null):N0} spots stopped, {spots.Count(s => s.Report is not null):N0} with gold grades ({coreNote}), {spots.Count(s => s.Land == "open"):N0} open to stake{(blind > 0 ? $", {blind:N0} with land status not checked (the province did not answer)" : "")}.";
        }
        finally { Gate.Release(); }
    }

    static async Task<List<(string Name, Geometry? G)>> LioAsync(int layer, string field, CancellationToken ct)
    {
        for (int attempt = 1; ; attempt++)
            try
            {
                var p = new Dictionary<string, string> { ["where"] = "1=1", ["outFields"] = field, ["returnGeometry"] = "true", ["outSR"] = "4326", ["geometryPrecision"] = "5", ["maxAllowableOffset"] = "0.0002", ["f"] = "json" };
                using var res = await Http.PostAsync(Lio + layer + "/query", new FormUrlEncodedContent(p), ct); res.EnsureSuccessStatusCode();
                var d = JsonNode.Parse(await res.Content.ReadAsStringAsync(ct))!.AsObject();
                if (d["error"] is { } e) throw new InvalidOperationException("Ontario land layer: " + e.ToJsonString());
                if (d["exceededTransferLimit"]?.GetValue<bool>() == true) throw new InvalidOperationException("Ontario land layer: not every area was returned.");
                return d["features"]!.AsArray().Select(f => (Mlas.Str(f!["attributes"]!.AsObject(), field),
                    Mlas.PolygonFromRings((f["geometry"]?["rings"]?.AsArray() ?? []).Select(r => r!.AsArray().Select(q => new[] { (double)q![0]!, (double)q[1]! }).ToList()).ToList()))).ToList();
            }
            catch (Exception) when (attempt < 3 && !ct.IsCancellationRequested) { await Task.Delay(5000, ct); }
    }

    // ---------- reading ----------
    static (DateTime Stamp, Book Book)? loaded;
    public static async Task<Book?> LoadAsync(IWebHostEnvironment web)
    {
        var path = AppData(web, "grading.json.gz");
        if (!File.Exists(path)) return null;
        var stamp = File.GetLastWriteTimeUtc(path);
        if (loaded is { } l && l.Stamp == stamp) return l.Book;
        await using var f = File.OpenRead(path); await using var z = new GZipStream(f, CompressionMode.Decompress);
        var b = (await JsonSerializer.DeserializeAsync<Book>(z))!; loaded = (stamp, b); return b;
    }

    static bool Known(Spot s) => s.Status is "Deposit" or "Past Producing Mine";
    /// <summary>How often a known deposit or past mine beats an ordinary showing, ties counting half (50 = a coin toss).</summary>
    static double? Beats(Book b, Func<Spot, double> score) => Auc(b.Spots.Where(s => Known(s) || s.Status.EndsWith("Occurrence")).Select(s => (Known(s), score(s))));
    /// <summary>How often a "yes" scores above a "no", ties counting half; values below 0 (not measured) left out.</summary>
    static double? Auc(IEnumerable<(bool Yes, double V)> xs)
    {
        double yes = 0, no = 0, win = 0;
        foreach (var g in xs.Select(x => (x.Yes, V: Math.Round(x.V, 6))).Where(x => x.V >= 0).GroupBy(x => x.V).OrderBy(g => g.Key))
        { int y = g.Count(x => x.Yes), n = g.Count() - y; win += y * (no + n / 2.0); yes += y; no += n; }
        return yes == 0 || no == 0 ? null : Math.Round(100 * win / yes / no);
    }

    /// <summary>One place, one row: records of the same metal family within 500 m sit under the best of them (More counts them). Best first.
    /// under (when given) is told which row each folded-in spot went under.</summary>
    static List<(Spot S, double Sc, int[] More)> Rows(IEnumerable<(Spot S, double Sc)> scored, Dictionary<string, Spot>? under)
    {
        var grid = new Dictionary<(string, int, int), List<(Spot S, int[] More)>>(); var rows = new List<(Spot S, double Sc, int[] More)>();
        foreach (var (s, sc) in scored.OrderByDescending(x => x.Sc).ThenBy(x => x.S.Id, StringComparer.Ordinal))
        {
            int cx = (int)Math.Floor(s.Lon * 100), cy = (int)Math.Floor(s.Lat * 100);
            var into = (from i in new[] { -1, 0, 1 } from j in new[] { -1, 0, 1 } from o in grid.GetValueOrDefault((s.Family, cx + i, cy + j)) ?? [] where Km(s.Lat, s.Lon, o.S.Lat, o.S.Lon) <= .5 select o).FirstOrDefault();
            if (into.More is not null) { into.More[0]++; if (under is not null) under[s.Id] = into.S; continue; }
            var more = new int[1]; rows.Add((s, sc, more));
            if (!grid.TryGetValue((s.Family, cx, cy), out var cell)) grid[(s.Family, cx, cy)] = cell = [];
            cell.Add((s, more));
        }
        return rows;
    }

    /// <summary>A spot's place on the whole graded list as the Admin page shows it with no filter (overall score, stopped spots left out). A spot folded in
    /// under a better one nearby gets that one's place (Under = its id). For "Rank my property"; the weights themselves are never sent.</summary>
    public sealed record Place(int Rank, int Of, double Score, string Grade, double Potential, double Practical, string? Under);
    public static Dictionary<string, Place> Places(Book b, Table t)
    {
        var w = b.Keys.Select(k => t.Criteria.FirstOrDefault(c => c.Key == k)?.Weight ?? 0).ToArray();
        bool Pot(string k) => (t.Criteria.FirstOrDefault(c => c.Key == k)?.Score ?? "potential") != "practical";
        double Part(Spot s, Func<string, bool> use)
        {
            double got = 0, of = 0;
            for (int i = 0; i < s.V.Length; i++) if (s.V[i] >= 0 && use(b.Keys[i])) { got += s.V[i] * w[i]; of += w[i]; }
            return of == 0 ? 0 : got / of * 100;
        }
        string Letter(double sc) => t.Grades.OrderByDescending(g => g.From).First(g => Math.Round(sc) >= g.From).Letter;
        var under = new Dictionary<string, Spot>();
        var rows = Rows(b.Spots.Where(s => s.Stop is null).Select(s => (S: s, Sc: Part(s, _ => true))), under);
        var places = new Dictionary<string, Place>();
        for (int i = 0; i < rows.Count; i++)
        {
            var s = rows[i].S;
            places[s.Id] = new(i + 1, rows.Count, Math.Round(rows[i].Sc), Letter(rows[i].Sc), Math.Round(Part(s, Pot)), Math.Round(Part(s, k => !Pot(k))), null);
        }
        foreach (var (id, top) in under) if (places.TryGetValue(top.Id, out var p)) places[id] = p with { Under = top.Id };
        return places;
    }

    /// <summary>Geology-only reading of any ground (for "Rank my property" where no graded record is on or near it): the four lines that need no showing
    /// (mines nearby, host rock, fault, rock contact), measured exactly as Build does, at the centre and up to 48 more points spread over the ground; the best
    /// point per metal family is compared with the same four lines of every graded record of that family. Pct = share of those records that score lower.
    /// It is not a grade: there is no showing, so the "what has been found" and "test results" lines are missing, and it says so.</summary>
    public sealed record GeoRead(string Family, string Name, double Score, double Pct, int Of, double Lat, double Lon, string[] Why);
    public static async Task<List<GeoRead>> GeologyAsync(AppDbContext db, IWebHostEnvironment web, Book b, Geometry ground, CancellationToken ct)
    {
        string[] keys = ["camp", "rock", "fault", "contact"];
        var t = Current(web).Table;
        var w = keys.ToDictionary(k => k, k => t.Criteria.FirstOrDefault(c => c.Key == k)?.Weight ?? 0);
        if (w.Values.Sum() <= 0) return [];
        var idx = keys.ToDictionary(k => k, k => Array.IndexOf(b.Keys, k));
        if (idx.Values.Any(i => i < 0)) return [];

        // points: the centre, then a grid over the ground (about 7 x 7), keeping those inside
        var env = ground.EnvelopeInternal; var pts = new List<(double Lat, double Lon)> { (ground.InteriorPoint.Y, ground.InteriorPoint.X) };
        for (int i = 0; i < 7; i++) for (int j = 0; j < 7; j++)
        {
            double lo = env.MinX + (i + .5) * env.Width / 7, la = env.MinY + (j + .5) * env.Height / 7;
            if (ground.Contains(Gf.CreatePoint(new Coordinate(lo, la)))) pts.Add((la, lo));
        }
        var big = Box(env.Centre.Y, env.Centre.X, 0); big.ExpandToInclude(env); var k10 = big.Copy(); k10.ExpandBy(10 / Kx(env.Centre.Y), 10 / Ky); var k2 = big.Copy(); k2.ExpandBy(2 / Kx(env.Centre.Y), 2 / Ky);
        var area = Mlas.Geographic(Gf.ToGeometry(k2)); var near = Mlas.Geographic(Gf.ToGeometry(big));   // SQL geography wants the outer ring counter-clockwise
        var rocks = (await db.OgsBedrocks.AsNoTracking().Where(x => x.Shape != null && x.Shape.Intersects(near)).Select(x => new { x.Shape, x.Group, x.Strat }).ToListAsync(ct))
            .Select(x => (P: PreparedGeometryFactory.Prepare(x.Shape!), G: x.Shape!, Grp: x.Group == "sediment" && x.Strat?.Contains("Cobalt Group", StringComparison.OrdinalIgnoreCase) == true ? "cobalt" : x.Group ?? "other")).ToList();
        var faults = await db.OgsFaults.AsNoTracking().Where(x => x.Shape != null && x.Shape.Intersects(area)).Select(x => x.Shape!).ToListAsync(ct);
        var mines = (await db.MdiOccurrences.AsNoTracking().Where(m => m.Lat >= k10.MinY && m.Lat <= k10.MaxY && m.Lon >= k10.MinX && m.Lon <= k10.MaxX
                && (m.Status == "Producing Mine" || m.Status == "Past Producing Mine" || m.Status == "Deposit")).Select(m => new { m.Primary, m.Lat, m.Lon }).ToListAsync(ct))
            .Select(m => (Fam: FamilyOf(m.Primary), m.Lat, m.Lon)).Where(m => m.Fam is not null).ToList();

        var list = new List<GeoRead>();
        foreach (var (fam, name, _) in Families)
        {
            (double Sc, double Lat, double Lon, string[] Why) best = (-1, 0, 0, []);
            foreach (var (lat, lon) in pts)
            {
                var pt = Gf.CreatePoint(new Coordinate(lon, lat));
                int camp = mines.Count(m => m.Fam == fam && Km(lat, lon, m.Lat, m.Lon) is > 1 and <= 10);
                var at = rocks.FirstOrDefault(x => x.P.Intersects(pt));
                double rv = at.Grp is null ? 0 : t.Rocks[fam].GetValueOrDefault(at.Grp, .3);
                double fk = faults.Select(g => LineKm(g, lat, lon)).DefaultIfEmpty(99).Min(), ck = at.G is null ? 99 : LineKm(at.G, lat, lon);
                var v = new Dictionary<string, (double V, string Why)>
                {
                    ["camp"] = (Steps(camp), camp == 0 ? "No mine or deposit of this kind 1 to 10 km away" : $"{camp} mine{S(camp)} or deposit{S(camp)} of this kind 1 to 10 km away"),
                    ["rock"] = (rv, at.Grp is null ? "No bedrock mapped here" : Prospect.RockNames.GetValueOrDefault(at.Grp, at.Grp)),
                    ["fault"] = (fk < .5 ? 1 : fk < 1 ? .7 : fk < 2 ? .4 : 0, fk < 2 ? $"{fk:0.0} km from a mapped fault" : "No mapped fault within 2 km"),
                    ["contact"] = (ck < .25 ? 1 : ck < .75 ? .5 : 0, ck < .75 ? $"{ck * 1000:0} m from a rock contact" : "No rock contact within 750 m"),
                };
                var sc = keys.Sum(k => v[k].V * w[k]) / w.Values.Sum() * 100;
                if (sc > best.Sc) best = (sc, lat, lon, keys.Select(k => v[k].Why).ToArray());
            }
            var theirs = b.Spots.Where(x => x.Family == fam && x.Stop is null).Select(x => keys.Sum(k => Math.Max(0, x.V[idx[k]]) * w[k]) / w.Values.Sum() * 100).ToList();
            if (theirs.Count == 0 || best.Sc < 0) continue;
            double lower = theirs.Count(x => x < best.Sc - 1e-9), same = theirs.Count(x => Math.Abs(x - best.Sc) <= 1e-9);
            list.Add(new(fam, name, Math.Round(best.Sc), Math.Round(100 * (lower + same / 2) / theirs.Count, 1), theirs.Count, Math.Round(best.Lat, 5), Math.Round(best.Lon, 5), best.Why));
        }
        return list.OrderByDescending(x => x.Pct).ToList();
    }

    public static object List(Book b, Table t, string? family, string? land, string? q, int take, string? by = null, string? sort = null, bool desc = false)
    {
        var w = b.Keys.Select(k => t.Criteria.FirstOrDefault(c => c.Key == k)?.Weight ?? 0).ToArray();
        bool Pot(string k) => (t.Criteria.FirstOrDefault(c => c.Key == k)?.Score ?? "potential") != "practical";
        double Total(Spot s) => s.V.Select((v, i) => v < 0 ? 0 : w[i]).Sum();
        double PartOf(double[] vs, Func<string, bool> use)
        {
            double got = 0, of = 0;
            for (int i = 0; i < vs.Length; i++) if (vs[i] >= 0 && use(b.Keys[i])) { got += vs[i] * w[i]; of += w[i]; }
            return of == 0 ? 0 : got / of * 100;
        }
        double Part(Spot s, Func<string, bool> use) => PartOf(s.V, use);
        Func<string, bool> sortBy = by == "potential" ? Pot : by == "practical" ? k => !Pot(k) : _ => true;
        string Letter(double s) => t.Grades.OrderByDescending(g => g.From).First(g => Math.Round(s) >= g.From).Letter;
        q = q?.Trim();

        var ranked = Rows(b.Spots.Where(s => (string.IsNullOrEmpty(family) || s.Family == family) && (land == "stopped") == (s.Stop is not null) && (land != "grades" || s.Report is not null)).Select(s => (S: s, Sc: Part(s, sortBy))), null)
            .Select((r, i) => (r.S, r.Sc, r.More, Rank: i + 1)).ToList();
        var hit = ranked.Where(r => (land is not ("held" or "open" or "private" or "closed") || r.S.Land == land || land == "closed" && r.S.Land == "unchecked")
            && (string.IsNullOrEmpty(q) || new[] { r.S.Name, r.S.Township, r.S.District, r.S.Holder, r.S.Id }.Any(x => x?.Contains(q, StringComparison.OrdinalIgnoreCase) == true))).ToList();
        // column sort (2026-12-24): reorders the whole match list before "take", so the first page is the true top; Rank keeps the ranking position
        IOrderedEnumerable<(Spot S, double Sc, int[] More, int Rank)>? o = sort switch
        {
            "potential" => desc ? hit.OrderByDescending(r => Part(r.S, Pot)) : hit.OrderBy(r => Part(r.S, Pot)),
            "practical" => desc ? hit.OrderByDescending(r => Part(r.S, k => !Pot(k))) : hit.OrderBy(r => Part(r.S, k => !Pot(k))),
            "name" or "metals" or "status" or "holder" => (Func<(Spot S, double Sc, int[] More, int Rank), string>)(sort switch { "name" => r => r.S.Name, "metals" => r => r.S.Metals, "status" => r => r.S.Status, _ => r => r.S.Holder }) is var key
                ? desc ? hit.OrderByDescending(r => string.IsNullOrEmpty(key(r)) ? 0 : 1).ThenByDescending(key, StringComparer.OrdinalIgnoreCase) : hit.OrderBy(r => string.IsNullOrEmpty(key(r)) ? 1 : 0).ThenBy(key, StringComparer.OrdinalIgnoreCase) : null,
            "rank" when desc => hit.OrderByDescending(r => r.Rank),
            _ => null,
        };
        if (o is not null) hit = o.ThenBy(r => r.Rank).ToList();
        // look-back: as of LookYear, did Potential put the later discoveries near the top?
        object? look = null;
        var pop = b.LookYear == 0 ? [] : b.Spots.Where(s => s.Then is not null && (s.First is null || s.First >= b.LookYear) && (string.IsNullOrEmpty(family) || s.Family == family)
                && (s.Status is "Deposit" or "Prospect" && s.First is not null || s.Status.EndsWith("Occurrence")))
            .Select(s => (S: s, Yes: s.Status is "Deposit" or "Prospect" && s.First is not null, Sc: PartOf(s.Then!, Pot))).OrderByDescending(x => x.Sc).ThenBy(x => x.S.Id, StringComparer.Ordinal).ToList();
        int found = pop.Count(x => x.Yes);
        if (found > 0 && found < pop.Count)
        {
            double In(double share) => Math.Round(100.0 * pop.Take((int)Math.Ceiling(pop.Count * share)).Count(x => x.Yes) / found);
            look = new
            {
                year = b.LookYear, spots = pop.Count, found, beats = Auc(pop.Select(x => (x.Yes, x.Sc))), top10 = In(.1), top25 = In(.25),
                lines = b.Keys.Select((k, i) => new { key = k, beats = Pot(k) ? Auc(pop.Select(x => (x.Yes, x.S.Then![i]))) : null }),
                best = pop.Select((x, i) => (x, i)).Where(p => p.x.Yes).Take(5).Select(p => new { p.x.S.Name, p.x.S.Status, first = p.x.S.First, place = Math.Round(100.0 * (p.i + 1) / pop.Count, 1) }),
            };
        }
        return new
        {
            look, by = by is "potential" or "practical" ? by : "total", sort = o is null ? "rank" : sort, desc,
            total = ranked.Count, matches = hit.Count, grades = t.Grades.Select(g => new { g.Letter, g.From, n = ranked.Count(r => Letter(r.Sc) == g.Letter) }),
            check = b.Keys.Select((k, i) => new { key = k, beats = k == "stage" ? null : Beats(b, s => s.V[i]) }),
            geology = Beats(b, s => Part(s, k => k is "rock" or "fault" or "contact")), untold = Beats(b, s => Part(s, k => k != "stage")),
            spots = hit.Take(take).Select(r => new
            {
                rank = r.Rank, score = Math.Round(r.Sc), grade = Letter(r.Sc), potential = Math.Round(Part(r.S, Pot)), practical = Math.Round(Part(r.S, k => !Pot(k))), more = r.More[0], r.S.Id, r.S.Name, r.S.Status, r.S.Metals, r.S.Township, r.S.District, r.S.Lat, r.S.Lon, r.S.Link, r.S.Holder, r.S.Stop, r.S.Note, r.S.Report, r.S.Page, r.S.Part,
                parts = r.S.V.Select((v, i) => new { key = b.Keys[i], label = t.Criteria.FirstOrDefault(c => c.Key == b.Keys[i])?.Label, points = v < 0 || Total(r.S) == 0 ? (double?)null : Math.Round(v * w[i] / Total(r.S) * 100, 1), of = v < 0 || Total(r.S) == 0 ? (double?)null : Math.Round(w[i] / Total(r.S) * 100, 1), why = r.S.Why[i] }),
            }),
        };
    }

    /// <summary>For the look-back map page (2026-12-24): every look-back showing with its Potential grade as of LookYear and whether it became a later find
    /// (a deposit or prospect first drilled in or after LookYear), plus the headline shares for all metals and for gold. Read-only; same population and score as List's "look".</summary>
    public static object? LookBack(Book b, Table t)
    {
        if (b.LookYear == 0) return null;
        var w = b.Keys.Select(k => t.Criteria.FirstOrDefault(c => c.Key == k)?.Weight ?? 0).ToArray();
        bool Pot(string k) => (t.Criteria.FirstOrDefault(c => c.Key == k)?.Score ?? "potential") != "practical";
        string Letter(double v) => t.Grades.OrderByDescending(g => g.From).First(g => Math.Round(v) >= g.From).Letter;
        double Sc(double[] vs) { double got = 0, of = 0; for (int i = 0; i < vs.Length; i++) if (vs[i] >= 0 && Pot(b.Keys[i])) { got += vs[i] * w[i]; of += w[i]; } return of == 0 ? 0 : got / of * 100; }
        List<(Spot S, bool Yes, double Sc)> Pop(string? fam) => b.Spots.Where(s => s.Then is not null && (s.First is null || s.First >= b.LookYear) && (fam is null || s.Family == fam)
                && (s.Status is "Deposit" or "Prospect" && s.First is not null || s.Status.EndsWith("Occurrence")))
            .Select(s => (S: s, Yes: s.Status is "Deposit" or "Prospect" && s.First is not null, Sc: Sc(s.Then!))).OrderByDescending(x => x.Sc).ThenBy(x => x.S.Id, StringComparer.Ordinal).ToList();
        object Head(string label, List<(Spot S, bool Yes, double Sc)> pop)
        {
            int found = pop.Count(x => x.Yes);
            double In(double share) => found == 0 ? 0 : Math.Round(100.0 * pop.Take((int)Math.Ceiling(pop.Count * share)).Count(x => x.Yes) / found);
            return new { family = label, showings = pop.Count, laterFinds = found, top10 = In(.1), top25 = In(.25), top50 = In(.5), chance = new { top10 = 10, top25 = 25, top50 = 50 } };
        }
        var all = Pop(null); var place = new Dictionary<string, double>();
        foreach (var fam in all.Select(x => x.S.Family).Distinct()) { var f = Pop(fam); for (int i = 0; i < f.Count; i++) place[f[i].S.Id] = Math.Round(100.0 * (i + 1) / f.Count, 1); }
        return new
        {
            asOf = b.LookYear, built = b.BuiltUtc,
            headline = new[] { Head("all metals", all), Head("gold", Pop("gold")) },
            limits = new { todaysVersions = new[] { "bedrock map", "list of known mines and showings" }, line = $"The bedrock map and the list of known mines are today's versions, not as of {b.LookYear}, so they flatter the result somewhat." },
            spots = all.Select(x => new { id = x.S.Id, lat = x.S.Lat, lon = x.S.Lon, family = x.S.Family, score = Math.Round(x.Sc), letter = Letter(x.Sc), topPctInFamily = place[x.S.Id], isLaterFind = x.Yes, firstDrilled = x.Yes ? x.S.First : null, source = x.S.Link }),
        };
    }
}
