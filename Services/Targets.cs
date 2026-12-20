using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;
using NetTopologySuite.Geometries.Prepared;
using NetTopologySuite.Index.Strtree;
using NetTopologySuite.IO;
using NetTopologySuite.Operation.Union;
using OreBrain.Data;

namespace OreBrain.Services;

/// <summary>
/// "Best targets" (FIRST DRAFT, 2026-12-19): the purple squares of the "Strong geology, little drilling" view (top 20% on geology alone, no recorded
/// hole within 500 m) joined into blocks, with who holds each one. Different from the deal list (Services/Deals.cs), which starts from the hottest
/// ground on ALL the evidence: this one starts from geology that has not been tested, whoever holds it.
/// Build (Admin › Public map layers): holders come from the holder map's file (Services/Holders.cs); the staking grid, withdrawals and private land are read
/// fresh from MLAS, lakes from Ontario's water layer. Kept in App_Data/targets.json.gz - no table, so no migration.
/// Serve: for the set that is on, add nearness to its ground and rank. Score out of 100: geology 40, size 30, nearness 30; every part is shown.
/// "Open" is the province's own staking-grid flag, never a gap between claims. People are never named.
/// </summary>
public static class Targets
{
    const string WaterUrl = "https://ws.lioservices.lrc.gov.on.ca/arcgis2/rest/services/LIO_OPEN_DATA/LIO_Open01/MapServer/25";
    const int MinCells = 4;          // 25 ha: smaller specks are noise at this map scale
    const double TopPct = 95;        // the dark purple squares
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(3) };
    static readonly SemaphoreSlim Gate = new(1, 1);
    static readonly GeometryFactory Gf = NetTopologySuite.NtsGeometryServices.Instance.CreateGeometryFactory(srid: 4326);

    public sealed class Cell { public double Lat { get; set; } public double Lon { get; set; } public double Pct { get; set; } public string Kind { get; set; } = ""; public string Who { get; set; } = ""; public double Water { get; set; } }
    public sealed class Block
    {
        public int Id { get; set; } public string? Township { get; set; } public double Lat { get; set; } public double Lon { get; set; }
        public byte[] Wkb { get; set; } = []; public List<string> Geology { get; set; } = []; public List<string> Flags { get; set; } = []; public List<Cell> Cells { get; set; } = [];
    }
    public sealed class Book
    {
        public int ProspectRunId { get; set; } public DateTime BuiltUtc { get; set; } public DateTime HoldersUtc { get; set; } public double CellHa { get; set; }
        public string Note { get; set; } = ""; public List<Block> Blocks { get; set; } = [];
    }

    sealed class Layer<T>
    {
        readonly STRtree<(IPreparedGeometry G, T V)> tree = new();
        public int Count { get; private set; }
        public void Add(Geometry? g, T v) { if (g is null || g.IsEmpty) return; tree.Insert(g.EnvelopeInternal, (PreparedGeometryFactory.Prepare(g), v)); Count++; }
        public List<T> At(Point p) => tree.Query(p.EnvelopeInternal).Where(x => x.G.Contains(p)).Select(x => x.V).ToList();
    }

    static string PathOf(IWebHostEnvironment env) => Path.Combine(env.ContentRootPath, "App_Data", "targets.json.gz");

    // ---------- build ----------
    public static async Task<string> BuildAsync(AppDbContext db, IWebHostEnvironment web, CancellationToken ct = default)
    {
        await Gate.WaitAsync(ct);
        try
        {
            var t0 = DateTime.UtcNow;
            var heat = await db.ProspectRuns.AsNoTracking().Where(r => r.Current).OrderByDescending(r => r.Id).FirstOrDefaultAsync(ct) ?? throw new InvalidOperationException("build the heat map first.");
            var holderFile = Path.Combine(web.ContentRootPath, "App_Data", "claim-holders.json.gz");
            if (!File.Exists(holderFile)) throw new InvalidOperationException("build the holder map first.");
            var box = new Envelope(heat.West, heat.East, heat.South, heat.North);

            // who holds what: the holder map's blocks that reach the belt
            var held = new Layer<string>(); DateTime holdersUtc;
            await using (var f = File.OpenRead(holderFile))
            await using (var z = new GZipStream(f, CompressionMode.Decompress))
            {
                var b = (await JsonSerializer.DeserializeAsync<Holders.Book>(z, cancellationToken: ct))!;
                holdersUtc = b.BuiltUtc;
                var rd = new WKBReader(NetTopologySuite.NtsGeometryServices.Instance);
                foreach (var h in b.Holders)
                    foreach (var k in h.Blocks)
                        if (rd.Read(k.Wkb) is { } g && g.EnvelopeInternal.Intersects(box)) held.Add(g, h.Name);
            }

            // the province's staking grid, withdrawals, private land and townships, read fresh (same rules as Deals.cs)
            var today = t0.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var grid = new Layer<bool>();
            foreach (var (a, rings) in await ReadAsync(0, "CELL_STATUS_CODE,CELL_REOPENING_DATE", box, ct))
                grid.Add(Mlas.PolygonFromRings(rings), Mlas.Str(a, "CELL_STATUS_CODE") == "A" && string.CompareOrdinal(Mlas.Date(a, "CELL_REOPENING_DATE") ?? "", today) <= 0);
            var alien = new Layer<string>();
            foreach (var (a, rings) in await ReadAsync(11, "ALIENATION_CLASS", box, ct)) alien.Add(Mlas.PolygonFromRings(rings), Mlas.Str(a, "ALIENATION_CLASS"));
            var land = new Layer<string>();
            foreach (var (a, rings) in await ReadAsync(20, "DISPOSITION_LEGAL_RIGHT_DESC", box, ct)) land.Add(Mlas.PolygonFromRings(rings), Mlas.Str(a, "DISPOSITION_LEGAL_RIGHT_DESC"));
            var towns = new Layer<string>();
            foreach (var (a, rings) in await ReadAsync(14, "MNDM_NAME", box, ct)) towns.Add(Mlas.PolygonFromRings(rings), Mlas.Title(Mlas.Str(a, "MNDM_NAME")));
            var (water, lakes) = await WaterAsync(box, ct);
            if (held.Count == 0 || grid.Count == 0 || towns.Count == 0 || water.Count == 0) throw new InvalidOperationException("the province's services answered with nothing for a layer; the old list was kept.");

            // the purple squares, each with its holder, water share and things to check
            var (_, pct, drill) = await Prospect.GeoRanksAsync(db, heat);
            var why = await db.ProspectCells.AsNoTracking().Where(c => c.RunId == heat.Id).Select(c => new { c.Col, c.Row, c.Lat, c.Lon, c.Why }).ToListAsync(ct);
            double hLon = (why.Max(c => c.Lon) - why.Min(c => c.Lon)) / (heat.Cols - 1) / 2, hLat = (why.Max(c => c.Lat) - why.Min(c => c.Lat)) / (heat.Rows - 1) / 2;
            var cells = new Dictionary<(int C, int R), (Cell Cell, List<string> Flags, Dictionary<string, string> Geo, string? Lake)>();
            int purple = 0, outside = 0;
            foreach (var c in why)
            {
                int i = c.Row * heat.Cols + c.Col;
                if (Prospect.Gap(pct[i], drill[i]) is not (1 or 2)) continue;
                purple++;
                var pt = Gf.CreatePoint(new Coordinate(c.Lon, c.Lat));
                if (towns.At(pt).Count == 0 && grid.At(pt).Count == 0) { outside++; continue; }   // past the Quebec border
                var al = alien.At(pt); var la = land.At(pt); var who = held.At(pt).Distinct().Order(StringComparer.Ordinal).ToList();
                var flags = new List<string>();
                if (al.Contains("Nfp")) flags.Add("Protected research area: no disturbance allowed");
                if (al.Any(x => x is "N29" or "Nmc")) flags.Add("Needs the Minister's consent");
                if (al.Contains("Nara")) flags.Add("Aggregate (gravel) permit on it");
                if (al.Contains("Ws") || la.Contains("SR")) flags.Add("Surface rights are private or withdrawn");
                var (kind, name) = who.Count > 0 ? ("held", who.Count == 1 ? who[0] : string.Join(" and ", who) + " (overlapping titles)")
                    : al.Any(x => x is "Wsm" or "Wm" or "Nfp") ? ("closed", "Withdrawn from staking")
                    : la.Contains("MSR") ? ("closed", "Private land with its mining rights")
                    : grid.At(pt).Any(open => open) ? ("open", "Open to stake") : ("closed", "Not available to stake");
                int wet = 0; string? lake = null;
                foreach (var dx in new[] { -2 / 3.0, 0, 2 / 3.0 })
                    foreach (var dy in new[] { -2 / 3.0, 0, 2 / 3.0 })
                        if (water.At(Gf.CreatePoint(new Coordinate(c.Lon + dx * hLon, c.Lat + dy * hLat))) is [var w, ..]) { wet++; lake ??= w.Length > 0 ? w : null; }
                var geo = JsonNode.Parse(c.Why)!.AsArray().Where(w => (string?)w!["f"] is "Rock" or "Fault" or "Contact").ToDictionary(w => (string)w!["f"]!, w => (string)w!["c"]!);
                cells[(c.Col, c.Row)] = (new Cell { Lat = c.Lat, Lon = c.Lon, Pct = pct[i], Kind = kind, Who = name, Water = Math.Round(wet / 9.0, 2) }, flags, geo, lake);
            }

            // touching squares (sides, not corners) = one block
            var seen = new HashSet<(int, int)>(); var blocks = new List<Block>(); int small = 0, smallCells = 0;
            foreach (var start in cells.Keys.OrderBy(k => k.R).ThenBy(k => k.C))
            {
                if (!seen.Add(start)) continue;
                var keys = new List<(int C, int R)>(); var todo = new Queue<(int C, int R)>([start]);
                while (todo.TryDequeue(out var k))
                {
                    keys.Add(k);
                    foreach (var n in new[] { (k.C + 1, k.R), (k.C - 1, k.R), (k.C, k.R + 1), (k.C, k.R - 1) }) if (cells.ContainsKey(n) && seen.Add(n)) todo.Enqueue(n);
                }
                if (keys.Count < MinCells) { small++; smallCells += keys.Count; continue; }
                var cs = keys.Select(k => cells[k]).ToList();
                var shape = Mlas.Geographic(UnaryUnionOp.Union(cs.Select(c => Gf.ToGeometry(new Envelope(c.Cell.Lon - hLon * 1.01, c.Cell.Lon + hLon * 1.01, c.Cell.Lat - hLat * 1.01, c.Cell.Lat + hLat * 1.01))).ToList()));
                var mid = shape.InteriorPoint;
                string Share(int n) => n == cs.Count ? "all" : $"{Math.Max(1, Math.Round(100.0 * n / cs.Count)):0}%";
                var geology = cs.GroupBy(c => c.Geo["Rock"]).OrderByDescending(g => g.Count()).Take(2).Where(g => g.Count() * 10 >= cs.Count).Select(g => $"{g.Key} ({Share(g.Count())})").ToList();
                foreach (var f in new[] { "Fault", "Contact" }) { var g = cs.GroupBy(c => c.Geo[f]).OrderByDescending(x => x.Count()).First(); geology.Add($"{g.Key} ({Share(g.Count())})"); }
                var flagList = cs.SelectMany(c => c.Flags).GroupBy(x => x).OrderByDescending(g => g.Count()).Select(g => $"{g.Key} ({Share(g.Count())})").ToList();
                if (cs.Average(c => c.Cell.Water) >= 0.2)
                {
                    var lake = cs.Where(c => c.Lake is not null).GroupBy(c => c.Lake!).OrderByDescending(g => g.Count()).FirstOrDefault()?.Key;
                    flagList.Insert(0, $"About {100 * cs.Average(c => c.Cell.Water):0}% is under water{(lake is null ? "" : $" (mostly {lake})")}: the rock there is mapped from the shore and can only be drilled from ice or a barge");
                }
                blocks.Add(new Block
                {
                    Id = blocks.Count + 1, Township = cs.Select(c => towns.At(Gf.CreatePoint(new Coordinate(c.Cell.Lon, c.Cell.Lat))).FirstOrDefault()).OfType<string>().GroupBy(x => x).OrderByDescending(g => g.Count()).FirstOrDefault()?.Key,
                    Lat = Math.Round(mid.Y, 5), Lon = Math.Round(mid.X, 5), Wkb = new WKBWriter().Write(shape), Geology = geology, Flags = flagList, Cells = cs.Select(c => c.Cell).ToList(),
                });
            }
            if (blocks.Count == 0) throw new InvalidOperationException("no blocks found; the old list was kept.");
            var book = new Book
            {
                ProspectRunId = heat.Id, BuiltUtc = DateTime.UtcNow, HoldersUtc = holdersUtc, CellHa = heat.CellM * heat.CellM / 10000, Blocks = blocks,
                Note = $"{purple:N0} squares with strong geology and no recorded hole within 500 m; {outside:N0} past the Ontario border left out; {blocks.Count:N0} blocks kept, {small:N0} under {MinCells} squares left out ({smallCells:N0} squares). {lakes:N0} lakes and rivers checked.",
            };
            var path = PathOf(web);
            await using (var f = File.Create(path + ".new"))
            await using (var z = new GZipStream(f, CompressionLevel.Optimal)) await JsonSerializer.SerializeAsync(z, book, cancellationToken: ct);
            File.Move(path + ".new", path, true);
            return $"Targets list: {(DateTime.UtcNow - t0).TotalSeconds:N0} s. {book.Note}";
        }
        finally { Gate.Release(); }
    }

    /// <summary>One MLAS layer over the belt. The service sometimes answers "Error performing query operation" once and works the next time.</summary>
    static async Task<List<(JsonObject Attr, List<List<double[]>> Rings)>> ReadAsync(int layer, string fields, Envelope box, CancellationToken ct)
    {
        for (int attempt = 1; ; attempt++)
            try { return await Mlas.QueryAsync(layer, fields, "1=1", box, true, ct); }
            catch (InvalidOperationException) when (attempt < 4) { await Task.Delay(5000 * attempt, ct); }
    }

    /// <summary>Lakes and wide rivers (Ontario Hydro Network), 1 ha and up.</summary>
    static async Task<(Layer<string> Layer, int Count)> WaterAsync(Envelope box, CancellationToken ct)
    {
        var layer = new Layer<string>();
        for (int offset = 0; ; )
        {
            var p = new Dictionary<string, string>
            {
                ["where"] = "SYSTEM_CALCULATED_AREA >= 10000", ["outFields"] = "OFFICIAL_NAME_LABEL", ["returnGeometry"] = "true", ["outSR"] = "4326", ["geometryPrecision"] = "6", ["orderByFields"] = "OBJECTID", ["f"] = "json",
                ["resultOffset"] = offset.ToString(CultureInfo.InvariantCulture), ["resultRecordCount"] = "500", ["geometryType"] = "esriGeometryEnvelope", ["inSR"] = "4326", ["spatialRel"] = "esriSpatialRelIntersects",
                ["geometry"] = string.Join(",", new[] { box.MinX, box.MinY, box.MaxX, box.MaxY }.Select(v => v.ToString("R", CultureInfo.InvariantCulture))),
            };
            JsonObject d;
            for (int attempt = 1; ; attempt++)
                try
                {
                    using var res = await Http.PostAsync(WaterUrl + "/query", new FormUrlEncodedContent(p), ct);
                    res.EnsureSuccessStatusCode();
                    d = JsonNode.Parse(await res.Content.ReadAsStringAsync(ct))!.AsObject(); break;
                }
                catch (Exception) when (attempt < 3 && !ct.IsCancellationRequested) { await Task.Delay(5000, ct); }
            if (d["error"] is { } err) throw new InvalidOperationException("Ontario water layer: " + err.ToJsonString());
            var feats = d["features"]?.AsArray() ?? [];
            foreach (var f in feats)
                layer.Add(Mlas.PolygonFromRings((f!["geometry"]?["rings"]?.AsArray() ?? []).Select(r => r!.AsArray().Select(q => new[] { (double)q![0]!, (double)q[1]! }).ToList()).ToList()), Mlas.Str(f["attributes"]!.AsObject(), "OFFICIAL_NAME_LABEL"));
            if (feats.Count == 0 || d["exceededTransferLimit"]?.GetValue<bool>() != true) return (layer, layer.Count);
            offset += feats.Count;
        }
    }

    // ---------- serving ----------
    static (DateTime Stamp, Book Book, List<Geometry> Shapes)? loaded;
    static async Task<(DateTime Stamp, Book Book, List<Geometry> Shapes)?> LoadAsync(IWebHostEnvironment web)
    {
        var path = PathOf(web);
        if (!File.Exists(path)) return null;
        var stamp = File.GetLastWriteTimeUtc(path);
        if (loaded is { } l && l.Stamp == stamp) return l;
        await using var f = File.OpenRead(path);
        await using var z = new GZipStream(f, CompressionMode.Decompress);
        var book = (await JsonSerializer.DeserializeAsync<Book>(z))!;
        var rd = new WKBReader(NetTopologySuite.NtsGeometryServices.Instance);
        var v = (stamp, book, book.Blocks.Select(b => { var g = rd.Read(b.Wkb); g.SRID = 4326; return g; }).ToList());
        loaded = v;
        return v;
    }
    public static async Task<Book?> CurrentAsync(IWebHostEnvironment web) => (await LoadAsync(web))?.Book;

    public static void Map(WebApplication app) =>
        app.MapGet("/api/targets", async (HttpContext h, AppDbContext db, IWebHostEnvironment web) =>
        {
            h.Response.Headers.CacheControl = "private, no-store";
            if (await HighlightSets.CurrentAsync(h, db) is not { } set || await LoadAsync(web) is not { } d) return Results.NoContent();
            var run = await db.ProspectRuns.AsNoTracking().Where(r => r.Current).OrderByDescending(r => r.Id).Select(r => r.Id).FirstOrDefaultAsync();
            if (run != d.Book.ProspectRunId) return Results.NoContent();   // the heat map moved on: an old list would not match the purple on the map
            var ground = (await db.HighlightProperties.AsNoTracking().Where(p => p.SetId == set.Id && !p.IsNeighbour && p.Outline != null).Select(p => new { p.Name, p.Outline }).ToListAsync())
                .Where(p => !p.Outline!.IsEmpty).Select(p => (p.Name, G: p.Outline!)).ToList();
            var rows = d.Book.Blocks.Select((b, i) =>
            {
                var shape = d.Shapes[i]; int n = b.Cells.Count, top = b.Cells.Count(c => c.Pct >= TopPct);
                double ha = n * d.Book.CellHa, dry = b.Cells.Sum(c => 1 - c.Water) * d.Book.CellHa;
                var near = ground.Select(p => (p.Name, Km: Mlas.Km(shape, p.G))).OrderBy(x => x.Km).FirstOrDefault();
                double? km = near.Name is null ? null : near.Km;
                var mine = ground.Where(p => p.G.EnvelopeInternal.Intersects(shape.EnvelopeInternal)).Select(p => PreparedGeometryFactory.Prepare(p.G)).ToList();
                int own = mine.Count == 0 ? 0 : b.Cells.Count(c => mine.Any(g => g.Contains(Gf.CreatePoint(new Coordinate(c.Lon, c.Lat)))));
                double pGeo = Math.Round(15 + 25.0 * top / n, 1), pSize = Math.Round(30 * Math.Clamp(Math.Log(Math.Max(dry, 1) / 25) / Math.Log(1000 / 25.0), 0, 1), 1),
                    pNear = km is null ? 0 : Math.Round(30 * Math.Clamp(1 - (km.Value - 0.5) / 19.5, 0, 1), 1);
                var who = b.Cells.GroupBy(c => (c.Kind, c.Who)).OrderByDescending(g => g.Count()).Select(g => new { kind = g.Key.Kind, name = g.Key.Who, pct = Math.Round(100.0 * g.Count() / n), ha = Math.Round(g.Count() * d.Book.CellHa) }).ToList();
                return new
                {
                    b, shape, who, own, n, top, ha, dry, km, near.Name, score = Math.Round(pGeo + pSize + pNear, 1), open = b.Cells.Count(c => c.Kind == "open"),
                    why = new[]
                    {
                        new { what = top == 0 ? "Geology: in the top 20% of the belt" : $"Geology: top 20% of the belt, {(top == n ? "all" : $"{Math.Max(1, Math.Round(100.0 * top / n)):0}%")} of it in the top 5%", points = pGeo, of = 40 },
                        new { what = $"Size: {dry:N0} ha of dry land", points = pSize, of = 30 },
                        new { what = km is null ? "No outline for this set's ground yet" : own > 0 ? $"Reaches onto {near.Name}" : km < 0.05 ? $"Touches {near.Name}" : $"{km:0.0} km from {near.Name}", points = pNear, of = 30 },
                    },
                };
            }).OrderByDescending(r => r.score).ThenByDescending(r => r.n).ThenBy(r => r.b.Id).ToList();
            return Results.Json(new
            {
                built = d.Book.BuiltUtc, holders = d.Book.HoldersUtc, total = rows.Count,
                targets = rows.Take(60).Select((r, i) => new
                {
                    rank = i + 1, r.score, township = r.b.Township, ha = Math.Round(r.ha), dry = Math.Round(r.dry), water = Math.Round(100 * r.b.Cells.Average(c => c.Water)), topPct = Math.Round(100.0 * r.top / r.n), km = r.km is { } k ? Math.Round(k, 1) : (double?)null, nearName = r.Name,
                    own = Math.Round(100.0 * r.own / r.n), open = Math.Round(100.0 * r.open / r.n), r.who, r.why, geology = r.b.Geology, flags = r.b.Flags, lat = r.b.Lat, lon = r.b.Lon, geometry = HighlightSets.GeoJson(r.shape),
                }),
            });
        }).RequireAuthorization("DataRoom");
}
