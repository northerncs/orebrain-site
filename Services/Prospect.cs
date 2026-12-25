using System.Collections.Concurrent;
using System.Data;
using System.IO.Compression;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;
using NetTopologySuite.Index.Strtree;
using NetTopologySuite.Operation.Distance;
using OreBrain.Data;

namespace OreBrain.Services;

/// <summary>
/// The "where to look" heat map (FIRST DRAFT, 2026-12-18), from public data already loaded (Services/PublicGeo.cs). Deliberately simple and
/// transparent: "weights of evidence", the classic prospectivity method.
/// <list type="bullet">
/// <item>An area (see <see cref="Areas"/>) is cut into 250 m cells. Each cell gets six pieces of evidence: its bedrock group, distance to the nearest
/// mapped fault, distance to the nearest rock contact, MDI showings within 1 km, drill holes within 500 m, and how many assessment-work areas cover it.</item>
/// <item>Cells at known gold mines and deposits (MDI) are the "yes" examples. For every class of evidence the weight is
/// ln(share of deposit cells in that class / share of other cells in that class): positive = deposits are found there more often.</item>
/// <item>A cell's score is the sum of its six weights; the map shows its rank in the area.</item>
/// <item>Checks: 30% of the deposits hidden at random (stored in Check), and since 2026-12-25 whole camps hidden (CampCheck): the weights are learned
/// only outside the camp, and we see where the camp's mines rank. That is what using the method on a new area is like.</item>
/// </list>
/// Since 2026-12-25 (stage 1, the Ontario Abitibi, ~580,000 cells; plan Knowledge Base\2026-12-25-heat-map-next-area-plan.md) a cell stores its class
/// index per piece (<see cref="ProspectCell.Cls"/>) and the run stores the classes and weights once (<see cref="ProspectRun.Classes"/>); read the reasons
/// with <see cref="WhyOf"/>. Older runs keep the per-cell Why JSON, and every reader takes both.
/// Known limits (said on the map too): drilling and assessment work follow known mines, so they partly measure "already explored";
/// the six pieces are not independent; MDI coordinates and the 1:250 000 geology are coarse. A first draft to show the idea.
/// </summary>
public static class Prospect
{
    public const double CellKm = 0.25;

    /// <summary>A box the heat map can be built for. Camps = boxes hidden one at a time in the whole-camp check (each needs some deposits outside it).</summary>
    public sealed record Area(string Key, string Name, double W, double E, double S, double N, (string Name, double W, double E, double S, double N)[] Camps);
    public static readonly Area[] Areas =
    [
        new("kl", "Kirkland Lake–Larder Lake belt", -80.45, -79.45, 47.95, 48.30, []),
        new("abitibi", "Abitibi belt (Ontario part)", -82.6, -79.45, 47.55, 48.95,
            [("Timmins", -81.75, -80.85, 48.35, 48.65), ("Kirkland Lake–Larder Lake", -80.45, -79.45, 47.95, 48.30)]),
    ];

    static readonly GeometryFactory Gf = new();
    static readonly string[] DepositStatus = ["Producing Mine", "Past Producing Mine", "Past Producing Mine (Low Tonnage)", "Deposit"];
    public static readonly Dictionary<string, string> RockNames = new()
    {
        ["maficvolc"] = "Mafic–intermediate volcanic (greenstone)", ["felsicvolc"] = "Felsic volcanic", ["ultramafic"] = "Ultramafic",
        ["ironfm"] = "Iron formation", ["maficintr"] = "Mafic–intermediate intrusive", ["alkalic"] = "Alkalic / syenite", ["granitic"] = "Granitic intrusive",
        ["gneiss"] = "Gneiss, migmatite", ["sediment"] = "Sedimentary (Archean)", ["cobalt"] = "Cobalt Group cover (younger sedimentary)", ["paleozoic"] = "Paleozoic and younger", ["other"] = "Other rock", ["none"] = "No bedrock mapped",
    };
    static readonly SemaphoreSlim Gate = new(1, 1);

    /// <summary>Lon/lat to km from the area's south-west corner (flat, good to ~0.5% over a belt).</summary>
    sealed class Km(double w, double s, double lat0)
    {
        public readonly double W = w, S = s, Kx = 111.32 * Math.Cos(lat0 * Math.PI / 180), Ky = 110.57;
        public Coordinate P(double lon, double lat) => new((lon - W) * Kx, (lat - S) * Ky);
        public Geometry Proj(Geometry g) { var c = g.Copy(); c.Apply(new ToKm(this)); c.GeometryChanged(); return c; }
    }
    sealed class ToKm(Km k) : ICoordinateSequenceFilter
    {
        public bool Done => false; public bool GeometryChanged => true;
        public void Filter(CoordinateSequence seq, int i) { seq.SetX(i, (seq.GetX(i) - k.W) * k.Kx); seq.SetY(i, (seq.GetY(i) - k.S) * k.Ky); }
    }

    static readonly string[] Features = ["Rock", "Fault", "Contact", "Showings", "Drilling", "Assessment work"];
    const int NF = 6;

    // ---------- building ----------
    static volatile string status = "";
    static Task<string>? running;
    /// <summary>What the background build is doing ("" when idle), for Admin › Public map layers.</summary>
    public static string Status => status;
    public static bool Busy => running is { IsCompleted: false };
    public static string? LastResult { get; private set; }

    /// <summary>Starts a build in the background (own scope, so the page can return). False if one is already running.</summary>
    public static bool Start(IServiceScopeFactory scopes, string areaKey, bool makeCurrent)
    {
        if (Busy) return false;
        status = "Starting…";
        running = Task.Run(async () =>
        {
            try
            {
                using var s = scopes.CreateScope();
                var r = await BuildAsync(s.ServiceProvider.GetRequiredService<AppDbContext>(), areaKey, makeCurrent, m => status = m);
                return LastResult = r;
            }
            catch (Exception e) { return LastResult = "Heat map not built: " + e.Message; }
            finally { status = ""; }
        });
        return true;
    }

    /// <summary>Builds a new run for the area and returns a plain-words report. makeCurrent = false leaves the map as it is (Admins can preview the run
    /// on /map with ?heatrun=id, and make it current later with <see cref="MakeCurrentAsync"/>).</summary>
    public static async Task<string> BuildAsync(AppDbContext db, string areaKey = "kl", bool makeCurrent = true, Action<string>? progress = null, CancellationToken ct = default)
    {
        var a = Areas.FirstOrDefault(x => x.Key == areaKey) ?? throw new ArgumentException("No heat-map area called " + areaKey);
        progress ??= _ => { };
        await Gate.WaitAsync(ct);
        try
        {
            var t0 = DateTime.UtcNow;
            double W = a.W, E = a.E, S = a.S, N = a.N;
            var km = new Km(W, S, (S + N) / 2);
            double dLon = CellKm / km.Kx, dLat = CellKm / km.Ky;
            int cols = (int)Math.Ceiling((E - W) / dLon), rows = (int)Math.Ceiling((N - S) / dLat), n = cols * rows;
            var env = new Envelope(W - 0.05, E + 0.05, S - 0.05, N + 0.05);

            // ---- evidence sources, projected to km ----
            progress("Loading bedrock, faults, showings, drill holes and assessment work…");
            var rockTree = new STRtree<(Geometry G, Geometry Edge, string Grp)>();
            foreach (var b in await db.OgsBedrocks.AsNoTracking().Select(x => new { x.Shape, x.Group, x.Strat }).ToListAsync(ct))
                if (b.Shape is not null && b.Shape.EnvelopeInternal.Intersects(env)) { var g = km.Proj(b.Shape); rockTree.Insert(g.EnvelopeInternal, (g, g.Boundary, RockClass(b.Group, b.Strat))); }
            var faultTree = new STRtree<Geometry>();
            foreach (var f in await db.OgsFaults.AsNoTracking().Select(x => x.Shape).ToListAsync(ct))
                if (f is not null && f.EnvelopeInternal.Intersects(env)) { var g = km.Proj(f); faultTree.Insert(g.EnvelopeInternal, g); }
            var mdi = await db.MdiOccurrences.AsNoTracking().Where(m => m.Lon >= env.MinX && m.Lon <= env.MaxX && m.Lat >= env.MinY && m.Lat <= env.MaxY)
                .Select(m => new { m.MdiId, m.Name, m.Status, m.Primary, m.Lat, m.Lon }).ToListAsync(ct);
            var deposits = mdi.Where(m => DepositStatus.Contains(m.Status) && (m.Primary ?? "").Contains("Gold") && m.Lon >= W && m.Lon <= E && m.Lat >= S && m.Lat <= N)
                .OrderBy(m => m.MdiId, StringComparer.Ordinal).ToList();
            var depIds = deposits.Select(d => d.MdiId).ToHashSet();
            var deps = deposits.Select(d => (Lon: d.Lon, Lat: d.Lat)).ToList();
            var showTree = new STRtree<Coordinate>();
            foreach (var m in mdi.Where(m => !depIds.Contains(m.MdiId))) { var c = km.P(m.Lon, m.Lat); showTree.Insert(new Envelope(c), c); }
            var drillTree = new STRtree<Coordinate>();
            foreach (var d in await db.DrillHoles.AsNoTracking().Where(d => d.Lon >= env.MinX && d.Lon <= env.MaxX && d.Lat >= env.MinY && d.Lat <= env.MaxY)
                         .Select(d => new { d.Lon, d.Lat }).ToListAsync(ct)) { var c = km.P(d.Lon, d.Lat); drillTree.Insert(new Envelope(c), c); }
            var afriTree = new STRtree<Geometry>();
            foreach (var x in await db.AssessmentFiles.AsNoTracking()
                         .Where(x => x.MinLon <= env.MaxX && x.MaxLon >= env.MinX && x.MinLat <= env.MaxY && x.MaxLat >= env.MinY && x.MaxLon - x.MinLon < 0.5)
                         .Select(x => x.Shape).ToListAsync(ct))
                if (x is not null) { var g = km.Proj(x); if (!g.IsValid) g = g.Buffer(0); afriTree.Insert(g.EnvelopeInternal, g); }
            // the trees build themselves on the first query, which is not safe from several threads at once: build them here
            rockTree.Build(); faultTree.Build(); showTree.Build(); drillTree.Build(); afriTree.Build();

            // ---- the cells and their evidence classes (rows in parallel) ----
            var lat = new double[n]; var lon = new double[n]; var lab = new string[n][];
            int done = 0;
            Parallel.For(0, rows, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2), CancellationToken = ct }, r =>
            {
                for (int c = 0; c < cols; c++)
                {
                    int i = r * cols + c;
                    double lo = W + (c + 0.5) * dLon, la = N - (r + 0.5) * dLat;
                    var pc = km.P(lo, la); var pt = Gf.CreatePoint(pc);
                    var near = new Envelope(pc); near.ExpandBy(3);
                    var rock = rockTree.Query(new Envelope(pc)).FirstOrDefault(x => x.G.Contains(pt));
                    double fault = faultTree.Query(near).Select(g => DistanceOp.Distance(g, pt)).DefaultIfEmpty(9).Min();
                    double contact = rock.Edge is null ? 9 : DistanceOp.Distance(rock.Edge, pt);
                    var e1 = new Envelope(pc); e1.ExpandBy(1);
                    int shows = showTree.Query(e1).Count(x => x.Distance(pc) <= 1);
                    var e5 = new Envelope(pc); e5.ExpandBy(0.5);
                    int drill = drillTree.Query(e5).Count(x => x.Distance(pc) <= 0.5);
                    int afri = afriTree.Query(new Envelope(pc)).Count(g => g.Contains(pt));
                    lat[i] = la; lon[i] = lo;
                    lab[i] =
                    [
                        Label(0, rock.Grp ?? "none"),
                        fault < 0.5 ? "Under 0.5 km from a fault" : fault < 1 ? "0.5–1 km from a fault" : fault < 2 ? "1–2 km from a fault" : "Over 2 km from a fault",
                        contact < 0.25 ? "Under 250 m from a rock contact" : contact < 0.75 ? "250–750 m from a rock contact" : "Over 750 m from a rock contact",
                        shows == 0 ? "No other showings within 1 km" : shows == 1 ? "1 other showing within 1 km" : shows < 5 ? "2–4 other showings within 1 km" : "5+ other showings within 1 km",
                        drill == 0 ? "No drill holes within 500 m" : drill < 10 ? "1–9 drill holes within 500 m" : drill < 50 ? "10–49 drill holes within 500 m" : "50+ drill holes within 500 m",
                        afri <= 2 ? "0–2 assessment-work areas" : afri < 10 ? "3–9 assessment-work areas" : "10+ assessment-work areas",
                    ];
                }
                int d = Interlocked.Increment(ref done);
                if (d % 20 == 0) progress($"Reading the evidence: {100 * d / rows}% of {n:N0} squares");
            });

            // labels -> small numbers, one list per piece of evidence
            var names = Enumerable.Range(0, NF).Select(_ => new List<string>()).ToArray();
            var cls = new byte[n * NF];
            for (int f = 0; f < NF; f++)
            {
                var ix = new Dictionary<string, int>();
                for (int i = 0; i < n; i++)
                {
                    if (!ix.TryGetValue(lab[i][f], out var k)) { ix[lab[i][f]] = k = names[f].Count; names[f].Add(lab[i][f]); }
                    cls[i * NF + f] = (byte)k;
                }
            }
            lab = null!;
            var gr = new Grid(W, E, S, N, cols, rows, cls, Enumerable.Repeat(true, n).ToArray(), names.Select(x => x.ToArray()).ToArray(), new double[NF][], lat, lon);

            progress("Learning the weights and running the checks…");
            var all = Enumerable.Repeat(true, n).ToArray();
            // ---- held-out check: hide 30% of the deposits at random ----
            var rnd = new Random(18);
            var shuffled = deps.OrderBy(_ => rnd.Next()).ToList();
            int nTest = (int)Math.Round(shuffled.Count * 0.3);
            var test = shuffled.Take(nTest).ToList(); var train = shuffled.Skip(nTest).ToList();
            var wTrain = Learn(gr, all, gr.DepCells(train));
            var pctTest = Pct(Score(gr, wTrain, [0, 1, 2, 3, 4, 5], all), all);
            var pctGeo = Pct(Score(gr, wTrain, [0, 1, 2], all), all);
            var testPct = test.Select(d => pctTest[gr.At(d.Lon, d.Lat)]).ToList();
            var geoPct = test.Select(d => pctGeo[gr.At(d.Lon, d.Lat)]).ToList();
            string check = testPct.Count == 0 ? "No deposits to hold out." :
                $"Held-out check: {test.Count} of the {deposits.Count} known gold mines and deposits were hidden and the weights learned from the other {train.Count}. " +
                $"{testPct.Count(p => p >= 90)} of the {test.Count} hidden ones fall in the top 10% of the area, {testPct.Count(p => p >= 80)} in the top 20% " +
                $"(median rank: top {100 - Median(testPct):0}%). By chance it would be about 1 in 10 and 1 in 5. " +
                $"That is flattered by drilling and showings, which cluster at known mines. With geology alone (rock, fault, contact), " +
                $"{geoPct.Count(p => p >= 90)} of {test.Count} fall in the top 10% and {geoPct.Count(p => p >= 80)} in the top 20% (median rank: top {100 - Median(geoPct):0}%).";

            // ---- whole-camp check: hide a camp, learn only outside it, rank everything ----
            string? campCheck = null;
            if (a.Camps.Length > 0)
            {
                var parts = new List<string>();
                foreach (var camp in a.Camps)
                {
                    bool In(double lo, double la) => lo >= camp.W && lo <= camp.E && la >= camp.S && la <= camp.N;
                    var outside = Enumerable.Range(0, n).Select(i => !In(lon[i], lat[i])).ToArray();
                    var hidden = deps.Where(d => In(d.Lon, d.Lat)).ToList();
                    var known = deps.Where(d => !In(d.Lon, d.Lat)).ToList();
                    if (hidden.Count == 0 || known.Count == 0) continue;
                    var yes = gr.DepCells(known); yes.RemoveWhere(i => !outside[i]);
                    var w = Learn(gr, outside, yes);
                    var res = new List<string>();
                    foreach (var (mix, fs) in Mixes)
                    {
                        var p = Pct(Score(gr, w, fs, all), all);
                        var hp = hidden.Select(d => p[gr.At(d.Lon, d.Lat)]).ToList();
                        res.Add($"{mix}: {100.0 * hp.Count(x => x >= 90) / hp.Count:0}% of them in the top 10%, {100.0 * hp.Count(x => x >= 80) / hp.Count:0}% in the top 20% (median top {100 - Median(hp):0}%)");
                    }
                    parts.Add($"{camp.Name} hidden ({hidden.Count} mines and deposits; weights learned from the other {known.Count}, outside it): " + string.Join("; ", res) + ".");
                }
                if (parts.Count > 0) campCheck = "Whole-camp check, ranks over the whole area: " + string.Join(" ", parts) + " By chance it would be 10% and 20%.";
            }

            // ---- final model on all deposits ----
            var weights = Learn(gr, all, gr.DepCells(deps));
            var score = Score(gr, weights, [0, 1, 2, 3, 4, 5], all); var pct = Pct(score, all);
            var run = new ProspectRun
            {
                Area = a.Name, West = W, South = S, East = E, North = N, CellM = CellKm * 1000, Cols = cols, Rows = rows, Deposits = deposits.Count,
                Weights = JsonSerializer.Serialize(Enumerable.Range(0, NF).ToDictionary(f => Features[f], f => Enumerable.Range(0, names[f].Count).OrderByDescending(k => weights[f][k]).ToDictionary(k => names[f][k], k => weights[f][k]))),
                Classes = JsonSerializer.Serialize(Enumerable.Range(0, NF).Select(f => new ClassJ(Features[f], names[f].ToArray(), weights[f]))),
                Check = check, CampCheck = campCheck, Current = false,
            };
            db.ProspectRuns.Add(run);
            await db.SaveChangesAsync(ct);

            progress($"Saving {n:N0} squares…");
            var t = new DataTable();
            foreach (var (col, type) in new (string, Type)[] { ("RunId", typeof(int)), ("Col", typeof(int)), ("Row", typeof(int)), ("Lat", typeof(double)), ("Lon", typeof(double)),
                         ("Score", typeof(double)), ("Pct", typeof(double)), ("Why", typeof(string)), ("Cls", typeof(string)) }) t.Columns.Add(col, type);
            var cn = (SqlConnection)db.Database.GetDbConnection();
            bool opened = cn.State != ConnectionState.Open; if (opened) await cn.OpenAsync(ct);
            try
            {
                using var bulk = new SqlBulkCopy(cn) { DestinationTableName = "ProspectCells", BatchSize = 20000, BulkCopyTimeout = 600 };
                foreach (DataColumn dc in t.Columns) bulk.ColumnMappings.Add(dc.ColumnName, dc.ColumnName);
                for (int i = 0; i < n; i++)
                {
                    t.Rows.Add(run.Id, i % cols, i / cols, Math.Round(lat[i], 5), Math.Round(lon[i], 5), Math.Round(score[i], 3), pct[i], "",
                        string.Join(',', Enumerable.Range(0, NF).Select(f => cls[i * NF + f])));
                    if (t.Rows.Count == 50000) { await bulk.WriteToServerAsync(t, ct); t.Clear(); progress($"Saving squares: {100 * (i + 1) / n}%"); }
                }
                if (t.Rows.Count > 0) await bulk.WriteToServerAsync(t, ct);
            }
            finally { if (opened) await cn.CloseAsync(); }
            if (makeCurrent) await MakeCurrentAsync(db, run.Id);
            return $"Heat map run {run.Id} ({a.Name}): {n:N0} cells ({cols}×{rows}, {CellKm * 1000:0} m), learned from {deposits.Count} known gold mines and deposits, " +
                   $"{(DateTime.UtcNow - t0).TotalSeconds:N0} s. {(makeCurrent ? "It is now the map's heat map." : "Not on the map yet: preview it on /map?heatrun=" + run.Id + ", then make it current.")} {check} {campCheck}";
        }
        finally { Gate.Release(); }
    }

    /// <summary>Puts a run on the map (and so under Rank, 3D, targets and deals). Build the holder map, targets and deal list again after this.</summary>
    public static async Task MakeCurrentAsync(AppDbContext db, int runId)
    {
        if (!await db.ProspectRuns.AnyAsync(r => r.Id == runId)) throw new ArgumentException("No heat-map run " + runId);
        await db.ProspectRuns.Where(r => r.Current && r.Id != runId).ExecuteUpdateAsync(u => u.SetProperty(r => r.Current, false));
        await db.ProspectRuns.Where(r => r.Id == runId).ExecuteUpdateAsync(u => u.SetProperty(r => r.Current, true));
    }

    static readonly (string Name, int[] F)[] Mixes = [("geology + showings", [0, 1, 2, 3]), ("all evidence", [0, 1, 2, 3, 4, 5]), ("geology alone", [0, 1, 2])];

    /// <summary>Weights of evidence over the cells in <paramref name="use"/>, deposit cells = <paramref name="yes"/>. Same formula since run 1.</summary>
    static double[][] Learn(Grid g, bool[] use, HashSet<int> yes)
    {
        var w = new double[NF][];
        for (int f = 0; f < NF; f++)
        {
            int k = g.Labels[f].Length; var a = new int[k]; var b = new int[k]; int nYes = 0, nNo = 0;
            for (int i = 0; i < g.N; i++)
            {
                if (!use[i] || !g.Has[i]) continue;
                int c = g.Cls[i * NF + f];
                if (yes.Contains(i)) { a[c]++; nYes++; } else { b[c]++; nNo++; }
            }
            w[f] = Enumerable.Range(0, k).Select(x => Math.Round(Math.Log(((a[x] + 0.5) / (nYes + 0.5 * k)) / ((b[x] + 0.5) / (nNo + 0.5 * k))), 2)).ToArray();
        }
        return w;
    }
    static double[] Score(Grid g, double[][] w, int[] fs, bool[] use)
    {
        var s = new double[g.N];
        for (int i = 0; i < g.N; i++) if (use[i] && g.Has[i]) foreach (var f in fs) s[i] += w[f][g.Cls[i * NF + f]];
        return s;
    }
    /// <summary>Each cell's rank: the share of cells (of those used) that score lower, so a big tie counts against a cell, never for it.</summary>
    static double[] Pct(double[] s, bool[] use)
    {
        var sorted = Enumerable.Range(0, s.Length).Where(i => use[i]).Select(i => s[i]).Order().ToArray();
        return s.Select(x => Math.Round(100.0 * LowerBound(sorted, x) / sorted.Length, 1)).ToArray();
    }

    sealed record ClassJ(string f, string[] c, double[] w);

    /// <summary>A run's cells in memory: class index per cell and piece (Cls[i * 6 + f], i = row * cols + col), the class names and stored weights.</summary>
    internal sealed class Grid(double w, double e, double s, double n, int cols, int rows, byte[] cls, bool[] has, string[][] labels, double[][] weights, double[] lat, double[] lon)
    {
        public readonly double W = w, E = e, S = s, Nn = n; public readonly int Cols = cols, Rows = rows, N = cols * rows;
        public readonly byte[] Cls = cls; public readonly bool[] Has = has; public readonly string[][] Labels = labels; public readonly double[][] Weights = weights;
        public readonly double[] Lat = lat, Lon = lon;
        readonly Km km = new(w, s, (s + n) / 2);
        public int At(double lo, double la) => Math.Clamp((int)((Nn - la) / ((Nn - S) / Rows)), 0, Rows - 1) * Cols + Math.Clamp((int)((lo - W) / ((E - W) / Cols)), 0, Cols - 1);
        /// <summary>The cells whose centre is within 250 m of a deposit (+ half a cell's diagonal) and 400 m each way, exactly as since run 1.</summary>
        public HashSet<int> DepCells(IEnumerable<(double Lon, double Lat)> list)
        {
            var set = new HashSet<int>();
            foreach (var d in list)
            {
                var dc = km.P(d.Lon, d.Lat); int at = At(d.Lon, d.Lat), r0 = at / Cols, c0 = at % Cols;
                for (int r = Math.Max(0, r0 - 2); r <= Math.Min(Rows - 1, r0 + 2); r++)
                    for (int c = Math.Max(0, c0 - 2); c <= Math.Min(Cols - 1, c0 + 2); c++)
                    {
                        int i = r * Cols + c; if (!Has[i]) continue;
                        var cc = km.P(Lon[i], Lat[i]);
                        if (Math.Abs(cc.X - dc.X) <= 0.4 && Math.Abs(cc.Y - dc.Y) <= 0.4 && cc.Distance(dc) <= 0.25 + 0.177) set.Add(i);
                    }
            }
            return set;
        }
    }

    static readonly ConcurrentDictionary<int, Grid> Grids = new();
    static readonly ConcurrentDictionary<int, ClassJ[]> ClassCache = new();

    /// <summary>Loads a stored run's cells once (kept in memory). New runs read the Cls column; older runs the Why JSON.</summary>
    internal static async Task<Grid> GridAsync(AppDbContext db, ProspectRun run)
    {
        if (Grids.TryGetValue(run.Id, out var g)) return g;
        int n = run.Cols * run.Rows;
        var cls = new byte[n * NF]; var has = new bool[n]; var lat = new double[n]; var lon = new double[n];
        string[][] labels; double[][] weights;
        if (run.Classes is { } cj)
        {
            var k = JsonSerializer.Deserialize<ClassJ[]>(cj)!;
            labels = k.Select(x => x.c).ToArray(); weights = k.Select(x => x.w).ToArray();
            foreach (var c in await db.ProspectCells.AsNoTracking().Where(x => x.RunId == run.Id).Select(x => new { x.Col, x.Row, x.Lat, x.Lon, x.Cls }).ToListAsync())
            {
                int i = c.Row * run.Cols + c.Col; has[i] = true; lat[i] = c.Lat; lon[i] = c.Lon;
                var p = (c.Cls ?? "").Split(','); for (int f = 0; f < NF && f < p.Length; f++) cls[i * NF + f] = byte.Parse(p[f]);
            }
        }
        else
        {
            var names = Enumerable.Range(0, NF).Select(_ => new List<string>()).ToArray(); var wl = Enumerable.Range(0, NF).Select(_ => new List<double>()).ToArray();
            foreach (var c in await db.ProspectCells.AsNoTracking().Where(x => x.RunId == run.Id).Select(x => new { x.Col, x.Row, x.Lat, x.Lon, x.Why }).ToListAsync())
            {
                int i = c.Row * run.Cols + c.Col; has[i] = true; lat[i] = c.Lat; lon[i] = c.Lon;
                foreach (var e in JsonSerializer.Deserialize<Evidence[]>(c.Why) ?? [])
                {
                    int f = Array.IndexOf(Features, e.f); if (f < 0) continue;
                    int k = names[f].IndexOf(e.c); if (k < 0) { k = names[f].Count; names[f].Add(e.c); wl[f].Add(e.w); }
                    cls[i * NF + f] = (byte)k;
                }
            }
            labels = names.Select(x => x.ToArray()).ToArray(); weights = wl.Select(x => x.ToArray()).ToArray();
        }
        return Grids[run.Id] = new Grid(run.West, run.East, run.South, run.North, run.Cols, run.Rows, cls, has, labels, weights, lat, lon);
    }

    /// <summary>One piece of a cell's reasons. Lower-case names: serialised exactly as the old per-cell Why JSON [{f,c,w}].</summary>
    internal sealed record Evidence(string f, string c, double w);

    /// <summary>A cell's reasons, strongest first, from either storage: <paramref name="cls"/> with the run's Classes (since 2026-12-25), else the Why JSON.</summary>
    internal static Evidence[] WhyOf(ProspectRun run, string? why, string? cls)
    {
        if (run.Classes is { } cj && !string.IsNullOrEmpty(cls))
        {
            var k = ClassCache.GetOrAdd(run.Id, _ => JsonSerializer.Deserialize<ClassJ[]>(cj)!);
            var p = cls.Split(',');
            return Enumerable.Range(0, Math.Min(k.Length, p.Length)).Select(f => { int x = int.Parse(p[f]); return new Evidence(k[f].f, k[f].c[x], k[f].w[x]); })
                .OrderByDescending(e => Math.Abs(e.w)).ToArray();
        }
        return string.IsNullOrEmpty(why) ? [] : JsonSerializer.Deserialize<Evidence[]>(why) ?? [];
    }

    /// <summary>The bedrock group as the heat map uses it. The Cobalt Group (Huronian, about 2.2-2.45 billion years) lies on top of the Archean rocks
    /// that host the belt's gold, so it is its own class here (2026-12-20); the map layer keeps one "Sedimentary (Precambrian)" colour.</summary>
    static string RockClass(string grp, string? strat) => grp == "sediment" && strat?.Contains("Cobalt Group", StringComparison.OrdinalIgnoreCase) == true ? "cobalt" : grp;

    static string Label(int f, string cls) => f == 0 ? RockNames.GetValueOrDefault(cls, cls) : cls;
    static int LowerBound(double[] a, double x) { int lo = 0, hi = a.Length; while (lo < hi) { int m = (lo + hi) / 2; if (a[m] < x) lo = m + 1; else hi = m; } return lo; }
    static double Median(List<double> l) { var s = l.OrderBy(x => x).ToList(); return s.Count == 0 ? 0 : s.Count % 2 == 1 ? s[s.Count / 2] : (s[s.Count / 2 - 1] + s[s.Count / 2]) / 2; }

    // ---------- serving ----------
    static readonly ConcurrentDictionary<(int Run, string View), byte[]> Png = new();
    static readonly ConcurrentDictionary<(int, bool), (double[] Score, double[] Pct, string[] Drill)> GeoRanks = new();

    /// <summary>"Geology only": each cell's score and rank from rock, fault and contact alone, leaving out showings, drilling and assessment work.
    /// Worked out from the weights stored with the run (each piece of evidence is weighed by itself, so nothing needs rebuilding). Index = row * cols + col.
    /// Many cells tie, so a rank counts only the cells that score lower. Drill = the cell's stored drilling class.
    /// showings = true: the "Geology and showings, no drilling" view (2026-12-22) adds the other-showings-within-1-km weight, so it ranks without
    /// drilling or assessment work (174 scores in run 3: its top 1% is the 100 squares best on all four counts; no square reaches 0.1%).</summary>
    internal static async Task<(double[] Score, double[] Pct, string[] Drill)> GeoRanksAsync(AppDbContext db, ProspectRun run, bool showings = false)
    {
        if (GeoRanks.TryGetValue((run.Id, showings), out var r)) return r;
        var g = await GridAsync(db, run);
        int[] fs = showings ? [0, 1, 2, 3] : [0, 1, 2];
        var score = new double[g.N]; Array.Fill(score, double.NaN);
        var drill = new string[g.N]; Array.Fill(drill, "");
        for (int i = 0; i < g.N; i++)
        {
            if (!g.Has[i]) continue;
            score[i] = Math.Round(fs.Sum(f => g.Weights[f][g.Cls[i * NF + f]]), 2);
            drill[i] = g.Labels[4][g.Cls[i * NF + 4]];
        }
        var sorted = score.Where(x => !double.IsNaN(x)).Order().ToArray();
        return GeoRanks[(run.Id, showings)] = (score, score.Select(x => double.IsNaN(x) ? 0 : Math.Round(100.0 * LowerBound(sorted, x) / sorted.Length, 1)).ToArray(), drill);
    }

    /// <summary>"Strong geology, little drilling": top 20% on geology alone, with no or 1-9 recorded drill holes within 500 m. Drilling only picks
    /// the cells here, it never scores them. 0 = not in the view; 1 / 2 = no holes, top 5% / top 20%; 3 / 4 = a few holes, top 5% / top 20%.</summary>
    internal static int Gap(double geoPct, string drill)
    {
        int few = drill.StartsWith("No drill holes") ? 0 : drill.StartsWith("1–9 ") ? 2 : -1;
        return few < 0 || geoPct < 80 ? 0 : geoPct >= 95 ? few + 1 : few + 2;
    }
    static (byte, byte, byte, byte) GapColour(int gap) => gap switch
    {
        1 => (142, 0, 201, 230), 2 => (207, 139, 240, 190), 3 => (0, 127, 140, 230), 4 => (122, 211, 208, 180), _ => (0, 0, 0, 0),
    };
    /// <summary>The click card's reasons. Only Admins get the weights (audit SEC-9 / PROD-9, 2026-12-22: the method is not for partners);
    /// everyone else gets each reason with s = 1 (counts for the square) or -1 (against), and the card says "in favour" / "against".</summary>
    static object[] Plain(IEnumerable<Evidence> why, bool admin) => admin ? why.Cast<object>().ToArray()
        : why.Select(w => (object)new { w.f, w.c, s = w.w > 0 ? 1 : -1 }).ToArray();
    static bool IsGeology(Evidence w) => w.f is "Rock" or "Fault" or "Contact";
    static bool IsGeoShow(Evidence w) => w.f is "Rock" or "Fault" or "Contact" or "Showings";
    static readonly ConcurrentDictionary<int, HoldOut> HoldOuts = new();
    static readonly ConcurrentDictionary<int, Task> HoldOutsPending = new();

    /// <summary>The check's words for a click card without making the click wait: when it isn't worked out yet, it starts in the background
    /// (own DbContext) and the card says so. Start-up starts it too (see <see cref="Map"/>).</summary>
    static string HoldOutNow(IServiceScopeFactory scopes, ProspectRun run, string first)
    {
        if (HoldOuts.TryGetValue(run.Id, out var h)) return h.Text(first);
        HoldOutsPending.GetOrAdd(run.Id, id => Task.Run(async () =>
        {
            try { using var s = scopes.CreateScope(); await HoldOutAsync(s.ServiceProvider.GetRequiredService<AppDbContext>(), run); }
            finally { HoldOutsPending.TryRemove(run.Id, out _); }
        }));
        return "The held-out check for this mix is still being worked out (it takes about a minute after the server starts): click again shortly to see it.";
    }
    internal sealed record HoldOut(int Splits, int Hidden, int Deposits, (string Name, double Top10, double Top20, double Median)[] Mixes)
    {
        public string Text(string first)
        {
            string One((string Name, double Top10, double Top20, double Median) m) => $"{m.Name}: {m.Top10:0.0} of {Hidden} in the top 10% and {m.Top20:0.0} in the top 20% (median rank: top {100 - m.Median:0}%)";
            var f = Mixes.First(m => m.Name == first);
            return $"Held-out check, {Splits} times over: each time {Hidden} of the {Deposits} known gold mines and deposits were hidden at random and the weights learned from the rest. " +
                   $"On average, {One(f)}. By chance it would be about {Hidden * 0.1:0.0} and {Hidden * 0.2:0.0}. For comparison, " + string.Join("; ", Mixes.Where(m => m.Name != first).Select(One)) + ".";
        }
    }

    /// <summary>The held-out check redone from a stored run, so a new mix can be tested without a rebuild (2026-12-22): <paramref name="splits"/> random
    /// hidings of 30% of the deposits (seeds 1..n, deposits in MdiId order), the weights learned again from the rest each time (same formula as
    /// <see cref="BuildAsync"/>), and three mixes scored on the same splits: all evidence, geology alone, geology + showings. A hidden deposit's rank is its
    /// cell's (cells that score lower), so a big tie counts against a mix, never for it. Kept in memory per run.</summary>
    internal static async Task<HoldOut> HoldOutAsync(AppDbContext db, ProspectRun run, int splits = 20)
    {
        if (HoldOuts.TryGetValue(run.Id, out var h)) return h;
        var g = await GridAsync(db, run);
        var deps = (await db.MdiOccurrences.AsNoTracking().Where(m => m.Lon >= run.West && m.Lon <= run.East && m.Lat >= run.South && m.Lat <= run.North)
                .Select(m => new { m.MdiId, m.Status, m.Primary, m.Lat, m.Lon }).ToListAsync())
            .Where(m => DepositStatus.Contains(m.Status) && (m.Primary ?? "").Contains("Gold")).OrderBy(m => m.MdiId, StringComparer.Ordinal).Select(m => (m.Lon, m.Lat)).ToList();
        var near = deps.Select(d => g.DepCells([d]).ToArray()).ToArray();
        var top10 = new double[Mixes.Length]; var top20 = new double[Mixes.Length]; var all = Mixes.Select(_ => new List<double>()).ToArray();
        int nTest = (int)Math.Round(deps.Count * 0.3);
        for (int s = 1; s <= splits; s++)
        {
            var rnd = new Random(s); var order = Enumerable.Range(0, deps.Count).OrderBy(_ => rnd.Next()).ToList();
            var test = order.Take(nTest).ToList(); var yes = order.Skip(nTest).SelectMany(j => near[j]).ToHashSet();
            var w = Learn(g, g.Has, yes);
            for (int m = 0; m < Mixes.Length; m++)
            {
                var p = Pct(Score(g, w, Mixes[m].F, g.Has), g.Has);
                foreach (var j in test)
                {
                    double x = p[g.At(deps[j].Lon, deps[j].Lat)]; all[m].Add(x);
                    if (x >= 90) top10[m]++; if (x >= 80) top20[m]++;
                }
            }
        }
        return HoldOuts[run.Id] = new HoldOut(splits, nTest, deps.Count,
            Mixes.Select((x, m) => (x.Name, top10[m] / splits, top20[m] / splits, Median(all[m]))).ToArray());
    }

    /// <summary>The held-out check reworded for geology alone: how many were hidden, how geology did, and what chance would give.</summary>
    static string GeoCheck(string? check)
    {
        int a = check?.IndexOf(". ") ?? -1, b = check?.IndexOf("With geology alone") ?? -1;
        return a < 0 || b < a ? check ?? "" : check![..(a + 2)] + check[b..] + " By chance it would be about 1 in 10 and 1 in 5.";
    }

    /// <summary>The run as one small picture: a pixel per cell, coloured by rank (bottom 60% clear), or by <see cref="Gap"/>. Leaflet stretches it
    /// over the belt. view = "all", "geo", "geos" (geology and showings) or "gap".</summary>
    static async Task<byte[]> PngAsync(AppDbContext db, ProspectRun run, string view)
    {
        if (Png.TryGetValue((run.Id, view), out var b)) return b;
        (double[] Score, double[] Pct, string[] Drill)? g0 = view == "all" ? null : await GeoRanksAsync(db, run, view == "geos");
        var px = new byte[run.Cols * run.Rows * 4];
        foreach (var c in await db.ProspectCells.AsNoTracking().Where(x => x.RunId == run.Id).Select(x => new { x.Col, x.Row, x.Pct }).ToListAsync())
        {
            int n = c.Row * run.Cols + c.Col, i = n * 4;
            var (r, g, bl, a) = g0 is not { } k ? Colour(c.Pct) : view == "gap" ? GapColour(Gap(k.Pct[n], k.Drill[n])) : Colour(k.Pct[n]);
            px[i] = r; px[i + 1] = g; px[i + 2] = bl; px[i + 3] = a;
        }
        return Png[(run.Id, view)] = EncodePng(run.Cols, run.Rows, px);
    }
    public static (byte, byte, byte, byte) Colour(double pct) => pct switch
    {
        >= 99.9 => (28, 0, 16, 250), >= 99 => (128, 0, 38, 235), >= 95 => (210, 30, 30, 215), >= 90 => (245, 110, 30, 195), >= 80 => (250, 175, 50, 160),
        >= 60 => (255, 235, 120, 90), _ => (0, 0, 0, 0),
    };

    static byte[] EncodePng(int w, int h, byte[] rgba)
    {
        using var ms = new MemoryStream();
        ms.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        void Chunk(string type, byte[] data)
        {
            var len = BitConverter.GetBytes(data.Length); Array.Reverse(len); ms.Write(len);
            var td = System.Text.Encoding.ASCII.GetBytes(type).Concat(data).ToArray(); ms.Write(td);
            var crc = BitConverter.GetBytes(Crc(td)); Array.Reverse(crc); ms.Write(crc);
        }
        var hdr = new byte[13];
        void Be(int o, int v) { hdr[o] = (byte)(v >> 24); hdr[o + 1] = (byte)(v >> 16); hdr[o + 2] = (byte)(v >> 8); hdr[o + 3] = (byte)v; }
        Be(0, w); Be(4, h); hdr[8] = 8; hdr[9] = 6;
        Chunk("IHDR", hdr);
        using (var raw = new MemoryStream())
        {
            using (var z = new ZLibStream(raw, CompressionLevel.Optimal, leaveOpen: true))
                for (int y = 0; y < h; y++) { z.WriteByte(0); z.Write(rgba, y * w * 4, w * 4); }
            Chunk("IDAT", raw.ToArray());
        }
        Chunk("IEND", []);
        return ms.ToArray();
    }
    static readonly uint[] CrcTable = Enumerable.Range(0, 256).Select(n => { uint c = (uint)n; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1; return c; }).ToArray();
    static uint Crc(byte[] d) { uint c = 0xFFFFFFFF; foreach (var x in d) c = CrcTable[(c ^ x) & 0xFF] ^ (c >> 8); return c ^ 0xFFFFFFFF; }

    /// <summary>The current run, or (Admins only, to preview a run before it goes on the map) the run asked for by id.</summary>
    static async Task<ProspectRun?> RunAsync(AppDbContext db, int? id, System.Security.Claims.ClaimsPrincipal user, Microsoft.AspNetCore.Authorization.IAuthorizationService auth)
    {
        if (id is int k && (await Microsoft.AspNetCore.Authorization.AuthorizationServiceExtensions.AuthorizeAsync(auth, user, "Admin")).Succeeded)
            return await db.ProspectRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == k);
        return await db.ProspectRuns.AsNoTracking().Where(r => r.Current).OrderByDescending(r => r.Id).FirstOrDefaultAsync();
    }

    public static void Map(WebApplication app)
    {
        // work out the geology ranks and the held-out check in the background at start-up: loading the 46,000 stored cells takes ~30 s,
        // which otherwise lands on the first click in "Geology only" / "Geology + showings"
        app.Lifetime.ApplicationStarted.Register(() => _ = Task.Run(async () =>
        {
            try
            {
                using var scope = app.Services.CreateScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                if (await db.ProspectRuns.AsNoTracking().Where(r => r.Current).OrderByDescending(r => r.Id).FirstOrDefaultAsync() is not { } run) return;
                await GeoRanksAsync(db, run); await GeoRanksAsync(db, run, true); HoldOutNow(app.Services.GetRequiredService<IServiceScopeFactory>(), run, "");
            }
            catch (Exception e) { app.Logger.LogWarning(e, "Heat map: geology ranks not worked out at start-up; the first click will do it"); }
        }));
        app.MapGet("/api/geo/prospect", async (int? run, AppDbContext db, System.Security.Claims.ClaimsPrincipal user, Microsoft.AspNetCore.Authorization.IAuthorizationService auth) =>
        {
            if (await RunAsync(db, run, user, auth) is not { } r) return Results.NotFound();
            // top = the Top 0.1% squares' centres ([lat, lon]): /map rings them so the few darkest squares can be found zoomed out
            var top = await db.ProspectCells.AsNoTracking().Where(c => c.RunId == r.Id && c.Pct >= 99.9).Select(c => new[] { c.Lat, c.Lon }).ToListAsync();
            return Results.Json(new { r.Id, r.Area, bounds = new[] { new[] { r.South, r.West }, new[] { r.North, r.East } }, r.CellM, r.Deposits, r.Check, created = r.CreatedUtc, png = $"/api/geo/prospect/{r.Id}.png", geoPng = $"/api/geo/prospect/{r.Id}.png?view=geo", gapPng = $"/api/geo/prospect/{r.Id}.png?view=gap", geosPng = $"/api/geo/prospect/{r.Id}.png?view=geos", top });
        }).RequireAuthorization("DataRoom");
        app.MapGet("/api/geo/prospect/{id:int}.png", async (int id, string? view, AppDbContext db, HttpContext h) =>
        {
            if (await db.ProspectRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id) is not { } run) return Results.NotFound();
            h.Response.Headers.CacheControl = "private, max-age=3600";
            return Results.Bytes(await PngAsync(db, run, view is "geo" or "geos" or "gap" ? view : "all"), "image/png");
        }).RequireAuthorization("DataRoom");
        app.MapGet("/api/geo/prospect/at", async (double lat, double lon, string? view, int? runId, AppDbContext db, IServiceScopeFactory scopes, System.Security.Claims.ClaimsPrincipal user, Microsoft.AspNetCore.Authorization.IAuthorizationService auth) =>
        {
            if (await RunAsync(db, runId, user, auth) is not { } run) return Results.NotFound();
            if (lon < run.West || lon > run.East || lat < run.South || lat > run.North) return Results.NoContent();
            bool admin = (await Microsoft.AspNetCore.Authorization.AuthorizationServiceExtensions.AuthorizeAsync(auth, user, "Admin")).Succeeded;
            int col = (int)((lon - run.West) / ((run.East - run.West) / run.Cols)), row = (int)((run.North - lat) / ((run.North - run.South) / run.Rows));
            var cell = await db.ProspectCells.AsNoTracking().FirstOrDefaultAsync(c => c.RunId == run.Id && c.Col == col && c.Row == row);
            if (cell is not null && view is ("geo" or "geos" or "gap"))
            {
                bool shows = view == "geos";
                var (score, pct, drill) = await GeoRanksAsync(db, run, shows); int i = row * run.Cols + col;
                return Results.Json(new { Pct = pct[i], Score = admin ? score[i] : (double?)null, why = Plain(WhyOf(run, cell.Why, cell.Cls).Where(shows ? IsGeoShow : IsGeology), admin), run.Deposits, run.Area, Check = shows ? HoldOutNow(scopes, run, "geology + showings") + " Showings cluster at known mines, so this mix still leans toward the camps, though far less than all evidence." : GeoCheck(run.Check), run.CellM, geo = !shows, geos = shows, gap = view == "gap" ? Gap(pct[i], drill[i]) : (int?)null, drill = view == "gap" ? drill[i] : null });
            }
            return cell is null ? Results.NoContent() : Results.Json(new { cell.Pct, Score = admin ? cell.Score : (double?)null, why = Plain(WhyOf(run, cell.Why, cell.Cls), admin), run.Deposits, run.Area, run.Check, run.CellM });
        }).RequireAuthorization("DataRoom");
    }
}
