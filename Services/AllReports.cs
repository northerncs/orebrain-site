using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite;
using NetTopologySuite.Geometries;
using NetTopologySuite.Geometries.Prepared;
using NetTopologySuite.IO;
using OreBrain.Data;

namespace OreBrain.Services;

/// <summary>A Rank my property report for every property in Ontario, made ahead and kept (2026-12-24, Graham: "a similar report ... for every contiguous property
/// in Ontario", "Companies + private", huge ones "Split into ~20 km parts", "a chart of every piece of property and rankings").
/// Ground = (1) every property of Admin › Properties (each company's touching ground, blocks within ~500 m, plus the sets' and hand-set ones),
/// (2) every private holder's touching block from the holder map (named "Private holder – Township", people never named),
/// (3) anything wider or taller than ~24 km is cut into ~20 km squares named by where they sit (NW, N, NE ... with row/column past 3 x 3), and the whole
/// is a "master" row: best part first, the spread and a letter grid (no average: one strong corner would vanish in weak ground).
/// Each report is RankProperty.CoreAsync on the stored outline, tenure from the claim search list (MlasClaims): no MLAS question, no AI, no cost.
/// Kept in App_Data/all-reports (index.json.gz + r/{key}.json.gz). Made one at a time in the background with a pause after each (packing everything at once
/// starved SQL Server, 2026-12-23); Admin start/stop on /map/ranks; resumable (a report is skipped while its ground's fingerprint is unchanged).</summary>
public static class AllReports
{
    const double PartKm = 20, SplitOverKm = 24;
    static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    public sealed class Row
    {
        public string Key { get; set; } = "";
        public string Name { get; set; } = "";
        public string Kind { get; set; } = "";          // company / private / part / whole
        public string? Company { get; set; }
        public string? Town { get; set; }
        public double Ha { get; set; }
        public double Lat { get; set; }
        public double Lon { get; set; }
        public string? Whole { get; set; }            // a part: its master's key
        public string? Part { get; set; }             // a part: "NW", "Centre", "row 2, col 4 (NE)"
        public int R { get; set; }
        public int C { get; set; }
        public string? Fp { get; set; }               // ground fingerprint: same = no need to make it again
        public DateTime? Made { get; set; }
        public double Secs { get; set; }
        public string? Err { get; set; }
        // what the report says
        public string? Found { get; set; }            // "What's been found" letter
        public int? Rank { get; set; }
        public int? Of { get; set; }
        public double? Top { get; set; }
        public string? Basis { get; set; }            // on / near
        public string? Rec { get; set; }              // the record behind that letter
        public string? Geo { get; set; }              // "What the geology offers" letter
        public double? GeoPct { get; set; }
        public string? Fam { get; set; }
        public int Holes { get; set; }
        public int Near { get; set; }
        public int Files { get; set; }
        public int ReadFiles { get; set; }
        public int Shows { get; set; }
        public double? Heat { get; set; }
        public int Pieces { get; set; }
        public int? Due6 { get; set; }               // claims due within 6 months of the report (from the claim list; first 400 pieces)
        public string? NextDue { get; set; }
        public Dictionary<string, double>? Gp { get; set; }   // geology share per metal family (base, gold, nickel...), from the report's geology readings (2026-12-25, Graham: per-metal geology)
        public List<object[]>? Grid { get; set; }     // a master: [r, c, part, found, geo, key, rank, geoPct]
        public int Parts { get; set; }
        public int Rows { get; set; }
        public int Cols { get; set; }
    }
    sealed class Index { public DateTime Updated { get; set; } public List<Row> Rows { get; set; } = []; }
    sealed record Unit(Row Row, Geometry G);

    static string Dir(IWebHostEnvironment env) => Path.Combine(env.ContentRootPath, "App_Data", "all-reports");
    static string IndexPath(IWebHostEnvironment env) => Path.Combine(Dir(env), "index.json.gz");
    static string ReportPath(IWebHostEnvironment env, string key) => Path.Combine(Dir(env), "r", key + ".json.gz");

    // ---------- the list of ground ----------
    static async Task<List<Unit>> UnitsAsync(AppDbContext db, IWebHostEnvironment env, CancellationToken ct)
    {
        var list = new List<Unit>();
        var props = await db.Properties.AsNoTracking().Where(p => p.Outline != null)
            .Select(p => new { p.Slug, p.Name, Co = p.Company != null ? p.Company.Name : null, p.Operator, p.Townships, p.Outline, p.Ha }).ToListAsync(ct);
        foreach (var p in props)
        {
            var g = Clean(p.Outline!); if (g is null) continue;
            list.Add(new Unit(new Row { Key = "p-" + p.Slug, Name = p.Name, Kind = "company", Company = p.Co ?? p.Operator, Town = First(p.Townships) }, g));
        }

        // private holders' blocks, from the holder map's file (each person's touching ground is one block; the file never tells two people apart)
        var path = Path.Combine(env.ContentRootPath, "App_Data", "claim-holders.json.gz");
        if (File.Exists(path))
        {
            Holders.Book book;
            await using (var f = File.OpenRead(path))
            await using (var z = new GZipStream(f, CompressionMode.Decompress))
                book = (await JsonSerializer.DeserializeAsync<Holders.Book>(z, cancellationToken: ct))!;
            var towns = await TownGridAsync(db, ct);
            var rd = new WKBReader(NtsGeometryServices.Instance);
            var used = new HashSet<string>();
            foreach (var b in book.Holders.Where(h => h.Type == "private").SelectMany(h => h.Blocks))
            {
                var g = Clean(rd.Read(b.Wkb)); if (g is null) continue;
                var town = Town(towns, b.Lat, b.Lon);
                var key = "x-" + ClientSites.Slug(town ?? "ontario") + "-" + Hash($"{b.Lat:0.0000}|{b.Lon:0.0000}")[..6];
                if (!used.Add(key)) continue;
                list.Add(new Unit(new Row { Key = key, Name = "Private holder – " + (town ?? "Ontario"), Kind = "private", Company = "Private holder", Town = town }, g));
            }
        }

        // huge ground in ~20 km parts, plus its master row
        var outList = new List<Unit>();
        foreach (var u in list)
        {
            var e = u.G.EnvelopeInternal; var k = Math.Cos(e.Centre.Y * Math.PI / 180);
            double wKm = e.Width * 111.32 * k, hKm = e.Height * 110.57;
            u.Row.Ha = Math.Round(Ha(u.G), 1); u.Row.Lat = Math.Round(e.Centre.Y, 5); u.Row.Lon = Math.Round(e.Centre.X, 5);
            u.Row.Fp = Fingerprint(u.G);
            if (wKm <= SplitOverKm && hKm <= SplitOverKm) { outList.Add(u); continue; }
            int cols = Math.Max(1, (int)Math.Ceiling(wKm / PartKm)), rows = Math.Max(1, (int)Math.Ceiling(hKm / PartKm));
            double dw = e.Width / cols, dh = e.Height / rows;
            var whole = u.Row; whole.Kind = "whole"; whole.Rows = rows; whole.Cols = cols;
            outList.Add(new Unit(whole, u.G));
            var prep = PreparedGeometryFactory.Prepare(u.G);
            for (var r = 0; r < rows; r++)          // r = 0 is the north row
                for (var c = 0; c < cols; c++)
                {
                    var tile = new Envelope(e.MinX + c * dw, e.MinX + (c + 1) * dw, e.MaxY - (r + 1) * dh, e.MaxY - r * dh);
                    var tg = u.G.Factory.ToGeometry(tile);
                    if (!prep.Intersects(tg)) continue;
                    Geometry piece;
                    try { piece = u.G.Intersection(tg); } catch { piece = u.G.Buffer(0).Intersection(tg); }
                    var pg = Clean(piece); if (pg is null || Ha(pg) < 1) continue;
                    var label = Where(r, c, rows, cols);
                    var pe = pg.EnvelopeInternal;
                    outList.Add(new Unit(new Row
                    {
                        Key = whole.Key + "--" + (r + 1) + "-" + (c + 1), Name = whole.Name + " – " + label, Kind = "part", Company = whole.Company, Town = whole.Town,
                        Whole = whole.Key, Part = label, R = r + 1, C = c + 1, Ha = Math.Round(Ha(pg), 1), Lat = Math.Round(pe.Centre.Y, 5), Lon = Math.Round(pe.Centre.X, 5), Fp = Fingerprint(pg),
                    }, pg));
                }
        }
        return outList;
    }

    /// <summary>Where a part sits: N/S by row thirds, W/E by column thirds ("Centre" in the middle); past 3 x 3 the row and column numbers go first.</summary>
    static string Where(int r, int c, int rows, int cols)
    {
        string Third(int i, int n, string a, string b) => n == 1 ? "" : n == 2 ? (i == 0 ? a : b) : (i * 3 < n ? a : (i + 1) * 3 > 2 * n ? b : "");
        var ns = Third(r, rows, "N", "S"); var we = Third(c, cols, "W", "E");
        var compass = ns + we; if (compass == "") compass = "Centre";
        return rows <= 3 && cols <= 3 ? compass : $"row {r + 1}, col {c + 1} ({compass})";
    }

    static Geometry? Clean(Geometry g)
    {
        if (g is null || g.IsEmpty) return null;
        if (!g.IsValid) g = g.Buffer(0);
        var polys = Enumerable.Range(0, g.NumGeometries).Select(g.GetGeometryN).SelectMany(x => x is Polygon p ? [p] : x is MultiPolygon m ? m.Geometries.OfType<Polygon>() : []).ToArray();
        if (polys.Length == 0) return null;
        Geometry o = polys.Length == 1 ? polys[0] : g.Factory.CreateMultiPolygon(polys);
        return Mlas.Geographic(o);
    }
    static double Ha(Geometry g) => g.Area * 110.57 * 111.32 * Math.Cos(g.EnvelopeInternal.Centre.Y * Math.PI / 180) * 100;
    static string Fingerprint(Geometry g)
    {
        var e = g.EnvelopeInternal;
        return Hash(string.Create(CultureInfo.InvariantCulture, $"{Ha(g):0.0}|{e.MinX:0.0000}|{e.MinY:0.0000}|{e.MaxX:0.0000}|{e.MaxY:0.0000}|{g.NumPoints}"))[..12];
    }
    static string Hash(string s) => Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(s))).ToLowerInvariant();
    static string? First(string? towns) => towns?.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();

    // townships by the claim search list's inside points, on a 0.05° grid (for naming private blocks)
    static async Task<Dictionary<(int, int), List<(double Lat, double Lon, string T)>>> TownGridAsync(AppDbContext db, CancellationToken ct)
    {
        var d = new Dictionary<(int, int), List<(double, double, string)>>();
        foreach (var c in await db.MlasClaims.AsNoTracking().Where(c => c.Township != null).Select(c => new { c.Lat, c.Lon, c.Township }).ToListAsync(ct))
        {
            var k = ((int)Math.Floor(c.Lat / .05), (int)Math.Floor(c.Lon / .05));
            (d.TryGetValue(k, out var l) ? l : d[k] = []).Add((c.Lat, c.Lon, c.Township!));
        }
        return d;
    }
    static string? Town(Dictionary<(int, int), List<(double Lat, double Lon, string T)>> grid, double lat, double lon)
    {
        int a = (int)Math.Floor(lat / .05), b = (int)Math.Floor(lon / .05);
        string? best = null; var bd = double.MaxValue;
        for (var i = -1; i <= 1; i++) for (var j = -1; j <= 1; j++)
                if (grid.TryGetValue((a + i, b + j), out var l))
                    foreach (var x in l) { var dd = (x.Lat - lat) * (x.Lat - lat) + (x.Lon - lon) * (x.Lon - lon); if (dd < bd) { bd = dd; best = x.T; } }
        return best is null ? null : ClaimSearch.Title(best);
    }

    // ---------- one report ----------
    static async Task<object> ReportAsync(Unit u, AppDbContext db, IWebHostEnvironment env, ILogger log, CancellationToken ct)
    {
        var e = u.G.EnvelopeInternal; var prep = PreparedGeometryFactory.Prepare(u.G);
        var claims = (await db.MlasClaims.AsNoTracking().Where(c => c.Lat >= e.MinY && c.Lat <= e.MaxY && c.Lon >= e.MinX && c.Lon <= e.MaxX)
                .Select(c => new { c.TenureId, c.Kind, c.Due, c.Status, c.Rights, c.Holders, c.Lat, c.Lon }).ToListAsync(ct))
            .Where(c => prep.Contains(u.G.Factory.CreatePoint(new Coordinate(c.Lon, c.Lat)))).OrderBy(c => c.TenureId).ToList();
        var rows = claims.Take(400).Select(c => (object)new
        {
            id = c.TenureId, kind = c.Kind, due = c.Due?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), status = c.Status, right = c.Rights,
            holders = (c.Holders ?? "").Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(Holder).ToList(),
        }).ToList();
        var r = u.Row;
        var asked = r.Kind == "part" ? $"{r.Name} (a ~{PartKm:0} km part of a bigger property)" : r.Name;
        return await RankProperty.CoreAsync(u.G, asked, null, null, [], rows, [], claims.Count, r.Town, false, db, env, log, ct,
            new { key = r.Key, name = r.Name, kind = r.Kind, company = r.Company, whole = r.Whole, part = r.Part, tenureFrom = "claim search list (MLAS, daily)" });
    }
    static object Holder(string s)
    {
        var m = System.Text.RegularExpressions.Regex.Match(s, @"^(.*?)\s*\((\d+(?:\.\d+)?)%\)$");
        return m.Success ? new { name = m.Groups[1].Value, pct = (double?)double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) } : new { name = s, pct = (double?)null };
    }

    static void Fill(Row r, JsonNode d)
    {
        var rt = d["rating"]; var gg = d["geoGrade"];
        r.Found = (string?)rt?["grade"]; r.Rank = (int?)rt?["rank"]; r.Of = (int?)rt?["of"]; r.Top = (double?)rt?["top"]; r.Basis = (string?)rt?["basis"];
        r.Rec = (string?)rt?["record"]?["name"] ?? (rt is null ? null : "Named after a person");
        r.Geo = (string?)gg?["grade"]; r.GeoPct = (double?)gg?["pct"]; r.Fam = (string?)gg?["family"];
        r.Holes = (int?)d["drilling"]?["on"]?["count"] ?? 0; r.Near = (int?)d["drilling"]?["near"]?["count"] ?? 0;
        r.Files = (int?)d["work"]?["files"] ?? 0; r.ReadFiles = (int?)d["work"]?["readCount"] ?? 0;
        r.Shows = (int?)d["records"]?["on"] ?? 0; r.Pieces = (int?)d["tenure"]?["count"] ?? 0;
        var made = ((DateTime?)d["made"] ?? DateTime.UtcNow).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var soon = ((DateTime?)d["made"] ?? DateTime.UtcNow).AddDays(183).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var dues = (d["tenure"]?["pieces"] as JsonArray ?? []).Select(x => (string?)x?["due"]).Where(x => !string.IsNullOrEmpty(x) && string.CompareOrdinal(x, made) >= 0).Order(StringComparer.Ordinal).ToList();
        r.Due6 = dues.Count(x => string.CompareOrdinal(x, soon) <= 0); r.NextDue = dues.FirstOrDefault();
        r.Heat = (int?)d["heat"]?["cells"] > 0 ? (double?)d["heat"]?["best"] : null;
        r.Town ??= (string?)d["township"];
        r.Gp = new();
        foreach (var x in d["geology"]?["read"] as JsonArray ?? [])
            if ((string?)x?["family"] is { } fam && (double?)x?["pct"] is { } pc) r.Gp[fam] = Math.Max(pc, r.Gp.GetValueOrDefault(fam));
    }

    // masters: best part first, spread, letter grid
    static void Masters(Index ix)
    {
        foreach (var w in ix.Rows.Where(x => x.Kind == "whole"))
        {
            var parts = ix.Rows.Where(p => p.Whole == w.Key).ToList();
            w.Parts = parts.Count;
            var done = parts.Where(p => p.Made is not null && p.Err is null).ToList();
            var bf = done.Where(p => p.Rank is not null).OrderBy(p => p.Rank).FirstOrDefault();
            w.Found = bf?.Found; w.Rank = bf?.Rank; w.Of = bf?.Of; w.Top = bf?.Top; w.Basis = bf?.Basis; w.Rec = bf is null ? null : bf.Rec + " (" + bf.Part + ")";
            var bg = done.Where(p => p.GeoPct is not null).OrderByDescending(p => p.GeoPct).FirstOrDefault();
            w.Geo = bg?.Geo; w.GeoPct = bg?.GeoPct; w.Fam = bg?.Fam;
            w.Holes = done.Sum(p => p.Holes); w.Near = done.Sum(p => p.Near); w.Files = done.Sum(p => p.Files); w.ReadFiles = done.Sum(p => p.ReadFiles);
            w.Shows = done.Sum(p => p.Shows); w.Pieces = done.Sum(p => p.Pieces); w.Due6 = done.Sum(p => p.Due6 ?? 0); w.NextDue = done.Select(p => p.NextDue).Where(x => x is not null).Order(StringComparer.Ordinal).FirstOrDefault(); w.Heat = done.Max(p => p.Heat);
            w.Gp = done.Where(p => p.Gp is not null).SelectMany(p => p.Gp!).GroupBy(kv => kv.Key).ToDictionary(g => g.Key, g => g.Max(kv => kv.Value));
            w.Made = done.Count == parts.Count && done.Count > 0 ? done.Max(p => p.Made) : null;
            w.Grid = parts.OrderBy(p => p.R).ThenBy(p => p.C).Select(p => new object[] { p.R, p.C, p.Part ?? "", p.Found ?? "", p.Geo ?? "", p.Key, p.Rank ?? 0, p.GeoPct ?? 0 }).ToList();
        }
    }

    // ---------- the file ----------
    static readonly SemaphoreSlim FileGate = new(1, 1);
    static async Task<Index> LoadAsync(IWebHostEnvironment env)
    {
        var p = IndexPath(env);
        if (!File.Exists(p)) return new Index();
        await using var f = File.OpenRead(p); await using var z = new GZipStream(f, CompressionMode.Decompress);
        return await JsonSerializer.DeserializeAsync<Index>(z, Web) ?? new Index();
    }
    // the search box's list, kept until the index file changes
    sealed record FindRow(Row Row, string Text, string K3);
    static (DateTime At, List<FindRow> Rows)? _find;
    static async Task<List<FindRow>> FindListAsync(IWebHostEnvironment env)
    {
        var p = IndexPath(env);
        var at = File.Exists(p) ? File.GetLastWriteTimeUtc(p) : DateTime.MinValue;
        if (_find is { } f && f.At == at) return f.Rows;
        Index ix;
        await FileGate.WaitAsync(); try { ix = await LoadAsync(env); } finally { FileGate.Release(); }
        var list = ix.Rows.Where(r => r.Kind != "part").Select(r =>
        {
            var k3 = r.Key;
            if (r.Kind == "whole" && r.Grid is { Count: > 0 })
            {
                static int RankOf(object[] g) => g.Length > 6 && int.TryParse(g[6]?.ToString(), out var n) && n > 0 ? n : int.MaxValue;
                k3 = r.Grid.OrderBy(RankOf).First()[5]?.ToString() ?? r.Key;
            }
            return new FindRow(r, string.Join(" ", new[] { r.Name, r.Company, r.Town }.Where(x => !string.IsNullOrEmpty(x))).ToLowerInvariant(), k3);
        }).ToList();
        _find = (at, list);
        return list;
    }
    static async Task SaveAsync(IWebHostEnvironment env, Index ix)
    {
        Masters(ix); ix.Updated = DateTime.UtcNow;
        Directory.CreateDirectory(Dir(env));
        var tmp = IndexPath(env) + ".tmp";
        await using (var f = File.Create(tmp)) await using (var z = new GZipStream(f, CompressionLevel.Optimal)) await JsonSerializer.SerializeAsync(z, ix, Web);
        File.Move(tmp, IndexPath(env), true);
    }

    // ---------- the background run ----------
    public sealed class State
    {
        public bool Running { get; set; }
        public DateTime? Started { get; set; }
        public int Total { get; set; }
        public int ToDo { get; set; }
        public int Done { get; set; }
        public int Failed { get; set; }
        public int Skipped { get; set; }
        public string? Current { get; set; }
        public double AvgSecs { get; set; }
        public string? Note { get; set; }
        public DateTime? Ended { get; set; }
    }
    static readonly State St = new();
    static CancellationTokenSource? Cts;

    static bool Start(IServiceScopeFactory scopes, IWebHostEnvironment env, ILogger log, int? limit, string? kind)
    {
        lock (St)
        {
            if (St.Running) return false;
            St.Running = true; St.Started = DateTime.UtcNow; St.Ended = null; St.Done = St.Failed = St.Skipped = St.Total = St.ToDo = 0; St.Current = "listing every property…"; St.Note = null; St.AvgSecs = 0;
            Cts = new CancellationTokenSource();
        }
        var ct = Cts.Token;
        _ = Task.Run(async () =>
        {
            try { await RunAsync(scopes, env, log, limit, kind, ct); }
            catch (OperationCanceledException) { St.Note = "Stopped."; }
            catch (Exception e) { log.LogError(e, "All property reports"); St.Note = "Stopped by an error: " + e.Message; }
            finally { lock (St) { St.Running = false; St.Current = null; St.Ended = DateTime.UtcNow; } }
        });
        return true;
    }

    static async Task RunAsync(IServiceScopeFactory scopes, IWebHostEnvironment env, ILogger log, int? limit, string? kind, CancellationToken ct)
    {
        List<Unit> units;
        using (var s = scopes.CreateScope()) { var db0 = s.ServiceProvider.GetRequiredService<AppDbContext>(); db0.Database.SetCommandTimeout(300); units = await UnitsAsync(db0, env, ct); }
        Index ix;
        await FileGate.WaitAsync(ct);
        try
        {
            ix = await LoadAsync(env);
            var old = ix.Rows.ToDictionary(r => r.Key);
            // carry over what is still the same ground; forget ground that is gone
            foreach (var u in units)
                if (old.TryGetValue(u.Row.Key, out var o) && o.Fp == u.Row.Fp && o.Made is not null && o.Err is null && u.Row.Kind != "whole" && File.Exists(ReportPath(env, o.Key)))
                { Copy(o, u.Row); }
            // summaries added later (claims due 2026-12-24, geology per metal 2026-12-25) are filled from the stored report, without making it again
            var refill = units.Where(u => u.Row.Made is not null && u.Row.Kind != "whole" && (u.Row.Due6 is null || u.Row.Gp is null)).ToList();
            for (var i = 0; i < refill.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                if (i % 200 == 0) St.Current = $"updating stored summaries ({i:N0} of {refill.Count:N0})…";
                try
                {
                    await using var f = File.OpenRead(ReportPath(env, refill[i].Row.Key)); await using var z = new GZipStream(f, CompressionMode.Decompress);
                    if (await JsonNode.ParseAsync(z, cancellationToken: ct) is { } node) Fill(refill[i].Row, node);
                }
                catch (Exception e) when (e is not OperationCanceledException) { log.LogWarning(e, "All property reports: refill {Key}", refill[i].Row.Key); }
            }
            var keep = units.Select(u => u.Row.Key).ToHashSet();
            foreach (var gone in old.Keys.Where(k => !keep.Contains(k))) { try { File.Delete(ReportPath(env, gone)); } catch { } }
            ix.Rows = units.Select(u => u.Row).ToList();
            await SaveAsync(env, ix);
        }
        finally { FileGate.Release(); }

        // order: companies, then parts of big ground, then private; biggest first within each
        int Order(string k) => k switch { "company" => 0, "part" => 1, _ => 2 };
        var todo = units.Where(u => u.Row.Kind != "whole" && u.Row.Made is null && (kind is null || u.Row.Kind == kind || kind == "part" && u.Row.Kind == "part"))
            .OrderBy(u => Order(u.Row.Kind)).ThenByDescending(u => u.Row.Ha).ToList();
        if (limit is > 0) todo = todo.Take(limit.Value).ToList();
        St.Total = units.Count(u => u.Row.Kind != "whole"); St.ToDo = todo.Count; St.Skipped = St.Total - units.Count(u => u.Row.Kind != "whole" && u.Row.Made is null);
        Directory.CreateDirectory(Path.Combine(Dir(env), "r"));
        var lastSave = DateTime.UtcNow; double sum = 0; var n = 0;
        try
        {
        foreach (var u in todo)
        {
            ct.ThrowIfCancellationRequested();
            St.Current = u.Row.Name + $" ({u.Row.Ha:N0} ha)";
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                using var s = scopes.CreateScope();
                var db = s.ServiceProvider.GetRequiredService<AppDbContext>();
                db.Database.SetCommandTimeout(180);
                using var one = CancellationTokenSource.CreateLinkedTokenSource(ct); one.CancelAfter(TimeSpan.FromMinutes(8));
                var rep = await ReportAsync(u, db, env, log, one.Token);
                var node = JsonSerializer.SerializeToNode(rep, Web)!;
                Fill(u.Row, node);
                var tmp = ReportPath(env, u.Row.Key) + ".tmp";
                await using (var f = File.Create(tmp)) await using (var z = new GZipStream(f, CompressionLevel.Optimal)) await JsonSerializer.SerializeAsync(z, node, Web);
                File.Move(tmp, ReportPath(env, u.Row.Key), true);
                u.Row.Made = DateTime.UtcNow; u.Row.Err = null; St.Done++;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception e)
            {
                log.LogWarning(e, "All property reports: {Key}", u.Row.Key);
                u.Row.Err = e.GetType().Name + ": " + (e.Message.Length > 200 ? e.Message[..200] : e.Message); u.Row.Made = null; St.Failed++;
            }
            u.Row.Secs = Math.Round(sw.Elapsed.TotalSeconds, 1);
            sum += u.Row.Secs; n++; St.AvgSecs = Math.Round(sum / n, 1);
            if ((DateTime.UtcNow - lastSave).TotalSeconds > 60)
            {
                await FileGate.WaitAsync(ct); try { await SaveAsync(env, ix); } finally { FileGate.Release(); }
                lastSave = DateTime.UtcNow;
            }
            // leave SQL Server room for people using the site: rest half as long as the report took (at least 1 s)
            await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(u.Row.Secs / 2, 1, 60)), ct);
        }
        }
        finally { await FileGate.WaitAsync(CancellationToken.None); try { await SaveAsync(env, ix); } finally { FileGate.Release(); } }
        St.Note = $"Finished: {St.Done:N0} made, {St.Failed:N0} failed.";
    }
    static void Copy(Row o, Row r)
    {
        r.Made = o.Made; r.Secs = o.Secs; r.Found = o.Found; r.Rank = o.Rank; r.Of = o.Of; r.Top = o.Top; r.Basis = o.Basis; r.Rec = o.Rec; r.Geo = o.Geo; r.GeoPct = o.GeoPct; r.Fam = o.Fam;
        r.Holes = o.Holes; r.Near = o.Near; r.Files = o.Files; r.ReadFiles = o.ReadFiles; r.Shows = o.Shows; r.Heat = o.Heat; r.Pieces = o.Pieces; r.Due6 = o.Due6; r.NextDue = o.NextDue; r.Gp = o.Gp; r.Town ??= o.Town;
    }

    /// <summary>A row's ground from its stored report's outline ([[[[lat, lon]...]]] polygons, first ring outer), or null.</summary>
    static async Task<Geometry?> GroundAsync(IWebHostEnvironment env, string key, GeometryFactory gf)
    {
        var p = ReportPath(env, key);
        if (!File.Exists(p)) return null;
        try
        {
            await using var f = File.OpenRead(p); await using var z = new GZipStream(f, CompressionMode.Decompress);
            if (await JsonNode.ParseAsync(z) is not { } d || d["outline"] is not JsonArray polys) return null;
            var list = new List<Polygon>();
            foreach (var poly in polys.OfType<JsonArray>())
            {
                var rings = poly.OfType<JsonArray>().Select(ring => ring.OfType<JsonArray>().Select(pt => new Coordinate((double)pt[1]!, (double)pt[0]!)).ToList())
                    .Where(c => c.Count >= 3).Select(c => { if (!c[0].Equals2D(c[^1])) c.Add(c[0].Copy()); return c.Count >= 4 ? gf.CreateLinearRing(c.ToArray()) : null; }).Where(x => x is not null).ToList();
                if (rings.Count > 0) list.Add(gf.CreatePolygon(rings[0], rings.Skip(1).ToArray()!));
            }
            return list.Count == 0 ? null : gf.CreateMultiPolygon(list.ToArray()).Buffer(0);
        }
        catch { return null; }
    }

    // ---------- web ----------
    public static void Map(WebApplication app)
    {
        static bool Ok(HttpContext h, IWebHostEnvironment env) => RankProperty.Allowed(h.User, env);
        app.MapGet("/api/ranks", async (HttpContext h, IWebHostEnvironment env) =>
        {
            h.Response.Headers.CacheControl = "private, no-store";
            if (!Ok(h, env)) return Results.StatusCode(403);
            var p = IndexPath(env);
            if (!File.Exists(p)) return Results.Json(new { updated = (DateTime?)null, rows = Array.Empty<Row>() });
            await FileGate.WaitAsync(); byte[] bytes; try { bytes = await File.ReadAllBytesAsync(p); } finally { FileGate.Release(); }
            h.Response.Headers.ContentEncoding = "gzip";
            return Results.Bytes(bytes, "application/json");
        }).RequireAuthorization("DataRoom");
        // the highlight set that is on: which rows are its own ground or its neighbours to watch (2026-12-25, Graham: "Mark client ground").
        // A row counts when its inside point lies in one of the set's property outlines; a whole counts when any of its parts does.
        // Only the set the login is on (HighlightSets.CurrentAsync), so one client's list is never shown to another.
        app.MapGet("/api/ranks/set", async (HttpContext h, IWebHostEnvironment env, AppDbContext db) =>
        {
            h.Response.Headers.CacheControl = "private, no-store";
            if (!Ok(h, env)) return Results.StatusCode(403);
            if (await HighlightSets.CurrentAsync(h, db) is not { } set) return Results.Json(new { set = (string?)null });
            // ...and its holder is one who holds at least a tenth of that property's claims (MLAS), so another holder's ground inside the outline isn't starred
            var raw = await db.HighlightProperties.AsNoTracking().Where(p => p.SetId == set.Id && p.Outline != null)
                .Select(p => new { p.Id, p.Name, p.IsNeighbour, p.Outline, Nums = p.Claims.Select(c => c.Kind == "patent" ? "PAT-" + c.Number : c.Kind == "lease" ? "LEA-" + c.Number : c.Number).ToList() }).ToListAsync();
            var nums = raw.SelectMany(p => p.Nums).Distinct().ToList();
            var who = (await db.MlasClaims.AsNoTracking().Where(m => nums.Contains(m.TenureId)).Select(m => new { m.TenureId, m.Holders, m.Clients }).ToListAsync())
                .GroupBy(m => m.TenureId).ToDictionary(g => g.Key, g => (g.First().Holders, g.First().Clients));
            static string Clean(string x) => System.Text.RegularExpressions.Regex.Replace(x, @"\s*\(\d+(\.\d+)?%\)\s*$", "").Trim().ToLowerInvariant();
            var props = raw.Select(p =>
            {
                // main holders by Set check's rule (10%+ of the property, each claim counted by the holder's share), so ★ and Set check agree
                var held = SetCheck.MainNames(p.Nums.Where(who.ContainsKey).Select(n => who[n]).ToList()).Select(Clean).ToHashSet();
                return (p.Name, p.IsNeighbour, Held: held, Shape: PreparedGeometryFactory.Prepare(p.Outline!));
            }).ToList();
            var ix = await LoadAsync(env);
            var gf = NtsGeometryServices.Instance.CreateGeometryFactory(4326);
            var own = new Dictionary<string, string>(); var near = new Dictionary<string, string>();
            // the row's own ground (its report's outline) must overlap the property's outline by a twentieth of the row; its map point
            // alone isn't enough (a joined block's point can sit outside it). Only rows near the property and held by its holders are read.
            foreach (var r in ix.Rows.Where(r => r.Kind != "whole" && r.Made is not null && r.Lat != 0))
            {
                foreach (var (name, nb, held, shape) in props)
                {
                    bool named = r.Name == name;
                    if (!named)
                    {
                        if (!held.Contains(Clean(r.Company ?? ""))) continue;
                        var env0 = shape.Geometry.EnvelopeInternal.Copy(); env0.ExpandBy(0.3);
                        if (!env0.Contains(r.Lon, r.Lat)) continue;
                        var g = await GroundAsync(env, r.Key, gf);
                        if (g is null || g.Area <= 0 || !shape.Intersects(g)) continue;
                        double over; try { over = shape.Geometry.Intersection(g).Area / g.Area; } catch { over = shape.Contains(g.InteriorPoint) ? 1 : 0; }
                        if (over < 0.05) continue;
                    }
                    if (nb) near.TryAdd(r.Key, name); else { own[r.Key] = name; near.Remove(r.Key); break; }
                }
            }
            foreach (var r in ix.Rows.Where(r => r.Whole is not null))
            {
                if (own.TryGetValue(r.Key, out var n)) own.TryAdd(r.Whole!, n);
                else if (near.TryGetValue(r.Key, out var m) && !own.ContainsKey(r.Whole!)) near.TryAdd(r.Whole!, m);
            }
            return Results.Json(new { set = set.Name, colour = HighlightSets.CleanColour(set.ColourAccent), nbr = HighlightSets.CleanColour(set.ColourNeighbour), own, near });
        }).RequireAuthorization("DataRoom");
        app.MapGet("/api/ranks/status", (HttpContext h, IWebHostEnvironment env) =>
        {
            h.Response.Headers.CacheControl = "private, no-store";
            return Ok(h, env) ? Results.Json(St, Web) : Results.StatusCode(403);
        }).RequireAuthorization("DataRoom");
        app.MapGet("/api/ranks/r/{key}", async (string key, HttpContext h, IWebHostEnvironment env) =>
        {
            h.Response.Headers.CacheControl = "private, no-store";
            if (!Ok(h, env)) return Results.Json(new { error = "Rank my property is open to Ore Brain's own team only for now." }, statusCode: 403);
            if (!System.Text.RegularExpressions.Regex.IsMatch(key, "^[a-z0-9-]{3,180}$")) return Results.NotFound();
            var p = ReportPath(env, key);
            if (!File.Exists(p)) return Results.Json(new { error = "That property's report hasn't been made yet." }, statusCode: 404);
            h.Response.Headers.ContentEncoding = "gzip";
            return Results.Bytes(await File.ReadAllBytesAsync(p), "application/json");
        }).RequireAuthorization("DataRoom");
        // the header's search box (2026-12-25, Graham: "an ajax drop down search of every property in ontario"): every typed word must start a word of the
        // name, company or township. Parts are left out (their whole stands for them); a whole opens at its best-ranked part (k3) since wholes have no report of their own.
        app.MapGet("/api/ranks/find", async (string? q, HttpContext h, IWebHostEnvironment env) =>
        {
            h.Response.Headers.CacheControl = "private, no-store";
            if (!Ok(h, env)) return Results.StatusCode(403);
            q = q?.Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(q) || q.Length < 2 || q.Length > 80) return Results.Json(Array.Empty<object>());
            var rows = await FindListAsync(env);
            var words = q.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            static bool Starts(string t, string w) => t.StartsWith(w) || t.Contains(" " + w) || t.Contains("-" + w) || t.Contains("(" + w) || t.Contains("–" + w);
            var hits = rows.Where(x => words.All(w => Starts(x.Text, w)))
                .OrderBy(x => x.Text.StartsWith(words[0]) ? 0 : 1).ThenBy(x => x.Row.Kind == "private" ? 1 : 0).ThenBy(x => x.Row.Rank ?? int.MaxValue).ThenBy(x => x.Row.Name.Length)
                .Take(12).ToList();
            return Results.Json(hits.Select(x => new { key = x.Row.Key, k3 = x.K3, name = x.Row.Name, kind = x.Row.Kind, town = x.Row.Town, ha = Math.Round(x.Row.Ha),
                found = x.Row.Found, geo = x.Row.Geo, rank = x.Row.Rank, of = x.Row.Of, lat = x.Row.Lat, lon = x.Row.Lon }));
        }).RequireAuthorization("DataRoom");
        // start / stop: Admins only; the custom header keeps another site from posting it (a cross-site form can't set headers)
        app.MapPost("/api/ranks/start", (int? limit, string? kind, HttpContext h, IWebHostEnvironment env, IServiceScopeFactory scopes) =>
        {
            if (h.Request.Headers["X-OB"] != "1") return Results.BadRequest();
            return Results.Json(new { started = Start(scopes, env, app.Logger, limit, kind is "company" or "private" or "part" ? kind : null) });
        }).RequireAuthorization("Admin");
        app.MapPost("/api/ranks/stop", (HttpContext h) =>
        {
            if (h.Request.Headers["X-OB"] != "1") return Results.BadRequest();
            Cts?.Cancel(); return Results.Json(new { stopping = St.Running });
        }).RequireAuthorization("Admin");
    }
}
