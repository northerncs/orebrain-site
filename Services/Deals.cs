using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;
using NetTopologySuite.Geometries.Prepared;
using NetTopologySuite.Index.Strtree;
using NetTopologySuite.Operation.Union;
using OreBrain.Data;

namespace OreBrain.Services;

/// <summary>
/// The deal filter (FIRST DRAFT, 2026-12-18): which of the hot heat-map cells could be got, and which sit next to a client's ground.
/// Build: take the top 10% of cells (for open ground also the top 20%, or the top 10% on geology alone), look up at each cell's centre who holds it in MLAS (read fresh), group touching cells with the same
/// holder (or all open) into targets. Serve: for the set that is on, drop its own ground and very large holders, add nearness, rank.
/// Score out of 100: heat map 30, geology alone 15, how gettable 30, nearness 25. Every part is shown with the target.
/// "Open" is the province's own flag on its staking grid, not a gap between claims. People's names are never stored or shown.
/// </summary>
public static class Deals
{
    const double HotPct = 90, OpenPct = 80, OpenGeoPct = 90;   // open ground gets a wider net: none of it is in the belt's top 10% (2026-12-18)
    const int MinCells = 2, SmallHolder = 50, LargeHolder = 300;
    // the map's "N km+ from the group" filter can be set up to this far, so group distances are measured out to it
    public const double GroupKmMax = 50;
    static readonly SemaphoreSlim Gate = new(1, 1);
    static readonly GeometryFactory Gf = NetTopologySuite.NtsGeometryServices.Instance.CreateGeometryFactory(srid: 4326);

    sealed record Piece(string Id, string Kind, string? Due);
    sealed record Ground(string Key, Piece Piece);
    sealed class Layer<T>
    {
        readonly STRtree<(IPreparedGeometry G, T V)> tree = new();
        public int Count { get; private set; }
        public void Add(Geometry? g, T v) { if (g is null || g.IsEmpty) return; tree.Insert(g.EnvelopeInternal, (PreparedGeometryFactory.Prepare(g), v)); Count++; }
        public List<T> At(Point p) => tree.Query(p.EnvelopeInternal).Where(x => x.G.Contains(p)).Select(x => x.V).ToList();
    }

    public static async Task<string> BuildAsync(AppDbContext db, CancellationToken ct = default)
    {
        await Gate.WaitAsync(ct);
        try
        {
            var t0 = DateTime.UtcNow;
            var heat = await db.ProspectRuns.AsNoTracking().Where(r => r.Current).OrderByDescending(r => r.Id).FirstOrDefaultAsync(ct)
                ?? throw new InvalidOperationException("build the heat map first.");
            var env = new Envelope(heat.West, heat.East, heat.South, heat.North);

            // ---- MLAS, read fresh: holders, tenure, withdrawals, private land with mining rights, the staking grid ----
            var clientsOf = new Dictionary<string, string[]>();      // tenure → client numbers
            var people = new HashSet<string>();                        // clients MLAS publishes as a person (a first and last name)
            foreach (var (a, _) in await Mlas.QueryAsync(25, "TENURE_NUMBER_ID,HOLDER", "1=1", env, false, ct))
            {
                var ids = new List<string>();
                foreach (Match m in Regex.Matches(Mlas.Str(a, "HOLDER"), @"\((\d{4,})\)([^()]*)"))
                {
                    ids.Add(m.Groups[1].Value);
                    if (m.Groups[2].Value.Any(char.IsLetter)) people.Add(m.Groups[1].Value);   // companies come with the number only
                }
                clientsOf[Mlas.Str(a, "TENURE_NUMBER_ID")] = ids.Distinct().Order(StringComparer.Ordinal).ToArray();
            }
            var names = new Dictionary<string, string>();             // client → company name, from claims with one holder
            var tenure = new Layer<Ground>();
            int noHolder = 0;
            foreach (var (layer, kind) in new[] { (3, "lease"), (4, "licence"), (5, "patent"), (1, "claim") })
                foreach (var (a, rings) in await Mlas.QueryAsync(layer, layer == 1 ? "TENURE_NUMBER_ID,CLAIM_DUE_DATE,HOLDER" : "TENURE_NUMBER_ID,DISPOSITION_LEGAL_RIGHT_DESC", "1=1", env, true, ct))
                {
                    if (layer != 1 && Mlas.Str(a, "DISPOSITION_LEGAL_RIGHT_DESC").StartsWith("Surface", StringComparison.OrdinalIgnoreCase)) continue;
                    var id = Mlas.Str(a, "TENURE_NUMBER_ID");
                    var cl = clientsOf.GetValueOrDefault(id) ?? [];
                    if (cl.Length == 0) noHolder++;
                    if (layer == 1 && cl.Length == 1 && !people.Contains(cl[0]) && Regex.Match(Regex.Replace(Mlas.Str(a, "HOLDER"), @"\s+", " "), @"^\(100\) ([^()]+)$") is { Success: true } m
                        && PublicGeo.IsCompany(m.Groups[1].Value)) names[cl[0]] = m.Groups[1].Value.Trim();
                    tenure.Add(Mlas.PolygonFromRings(rings), new Ground(cl.Length == 0 ? "?" : string.Join(",", cl), new Piece(id, kind, layer == 1 ? Mlas.Date(a, "CLAIM_DUE_DATE") : null)));
                }
            var alien = new Layer<string>();
            foreach (var (a, rings) in await Mlas.QueryAsync(11, "ALIENATION_CLASS", "1=1", env, true, ct)) alien.Add(Mlas.PolygonFromRings(rings), Mlas.Str(a, "ALIENATION_CLASS"));
            var land = new Layer<string>();
            foreach (var (a, rings) in await Mlas.QueryAsync(20, "DISPOSITION_LEGAL_RIGHT_DESC", "1=1", env, true, ct)) land.Add(Mlas.PolygonFromRings(rings), Mlas.Str(a, "DISPOSITION_LEGAL_RIGHT_DESC"));
            var grid = new Layer<(string Id, bool Open)>();
            var today = DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            foreach (var (a, rings) in await Mlas.QueryAsync(0, "CELL_KEY_ID,CELL_STATUS_CODE,CELL_REOPENING_DATE", "1=1", env, true, ct))
                grid.Add(Mlas.PolygonFromRings(rings), (Mlas.Str(a, "CELL_KEY_ID"), Mlas.Str(a, "CELL_STATUS_CODE") == "A" && string.CompareOrdinal(Mlas.Date(a, "CELL_REOPENING_DATE") ?? "", today) <= 0));
            var towns = new Layer<string>();
            foreach (var (a, rings) in await Mlas.QueryAsync(14, "MNDM_NAME", "1=1", env, true, ct)) towns.Add(Mlas.PolygonFromRings(rings), Mlas.Title(Mlas.Str(a, "MNDM_NAME")));
            if (tenure.Count == 0 || grid.Count == 0 || clientsOf.Count == 0) throw new InvalidOperationException("MLAS answered with no claims or no grid; the old list was kept.");

            // ---- the heat map, with a second rank from geology alone (rock + fault + contact) ----
            var cells = await db.ProspectCells.AsNoTracking().Where(c => c.RunId == heat.Id).Select(c => new { c.Col, c.Row, c.Lat, c.Lon, c.Pct, c.Why }).ToListAsync(ct);
            var geo = cells.Select(c => JsonNode.Parse(c.Why)!.AsArray().Where(w => (string?)w!["f"] is "Rock" or "Fault" or "Contact").Sum(w => (double)w!["w"]!)).ToArray();
            var sorted = geo.Order().ToArray();
            double GeoPct(double v) { int lo = 0, hi = sorted.Length; while (lo < hi) { int m = (lo + hi) / 2; if (sorted[m] < v - 1e-9) lo = m + 1; else hi = m; } return 100.0 * lo / sorted.Length; }

            // ---- who holds each hot cell ----
            var hot = new Dictionary<(int, int), (string Key, double Lat, double Lon, double Pct, double Geo, List<Piece> Pieces, List<string> Flags)>();
            int nHot = 0, hotOpen = 0, withdrawn = 0, priv = 0, unavailable = 0;
            for (int i = 0; i < cells.Count; i++)
            {
                var c = cells[i];
                double gp = GeoPct(geo[i]);
                bool isHot = c.Pct >= HotPct;
                if (!isHot && c.Pct < OpenPct && gp < OpenGeoPct) continue;
                if (isHot) nHot++;
                var pt = Gf.CreatePoint(new Coordinate(c.Lon, c.Lat));
                var al = alien.At(pt); var la = land.At(pt); var held = tenure.At(pt);
                if (!isHot && held.Count > 0) continue;   // the wider net is for open ground only
                var flags = new List<string>();
                if (al.Contains("Nfp")) flags.Add("Protected research area: no disturbance allowed");
                if (al.Any(x => x is "N29" or "Nmc")) flags.Add("Needs the Minister's consent");
                if (al.Contains("Nara")) flags.Add("Aggregate (gravel) permit on it");
                if (al.Contains("Ws") || la.Contains("SR")) flags.Add("Surface rights are private or withdrawn");
                string key; List<Piece> pieces;
                if (held.Count > 0)
                {
                    // patents, leases and licences come before a claim drawn over the same spot
                    var top = held.Where(h => h.Piece.Kind != "claim").DefaultIfEmpty(held[0]).First();
                    key = top.Key; pieces = held.Where(h => h.Key == key).Select(h => h.Piece).ToList();
                    if (al.Any(x => x is "Wsm" or "Wm")) flags.Add("Withdrawn from new staking");
                }
                else if (al.Any(x => x is "Wsm" or "Wm" or "Nfp")) { if (isHot) withdrawn++; continue; }
                else if (la.Contains("MSR")) { if (isHot) priv++; continue; }
                else if (grid.At(pt) is [var g, ..] && g.Open) { key = "open"; pieces = [new Piece(g.Id, "cell", null)]; }
                else { if (isHot) unavailable++; continue; }
                if (isHot && key == "open") hotOpen++;
                hot[(c.Col, c.Row)] = (key, c.Lat, c.Lon, c.Pct, gp, pieces, flags);
            }

            // ---- touching cells with the same holder = one target ----
            // half a cell, from the cells' own spacing (the run's box is a little smaller than columns × width)
            double hLon = (cells.Max(c => c.Lon) - cells.Min(c => c.Lon)) / (heat.Cols - 1) / 2, hLat = (cells.Max(c => c.Lat) - cells.Min(c => c.Lat)) / (heat.Rows - 1) / 2;
            var seen = new HashSet<(int, int)>();
            var targets = new List<DealTarget>();
            int specks = 0;
            foreach (var start in hot.Keys)
            {
                if (!seen.Add(start)) continue;
                var block = new List<(int C, int R)>(); var todo = new Queue<(int C, int R)>([start]);
                while (todo.TryDequeue(out var k))
                {
                    block.Add(k);
                    foreach (var n in new[] { (k.C + 1, k.R), (k.C - 1, k.R), (k.C, k.R + 1), (k.C, k.R - 1) })
                        if (hot.TryGetValue(n, out var v) && v.Key == hot[start].Key && seen.Add(n)) todo.Enqueue(n);
                }
                if (block.Count < MinCells) { specks++; continue; }
                var cs = block.Select(k => hot[k]).ToList();
                var shape = UnaryUnionOp.Union(cs.Select(c => Gf.ToGeometry(new Envelope(c.Lon - hLon * 1.01, c.Lon + hLon * 1.01, c.Lat - hLat * 1.01, c.Lat + hLat * 1.01))).ToList());
                var mid = shape.InteriorPoint;
                var key = cs[0].Key;
                string[] clients = key is "open" or "?" ? [] : key.Split(',');
                targets.Add(new DealTarget
                {
                    Open = key == "open", Clients = clients.Length == 0 ? null : key.Length <= 200 ? key : key[..key.LastIndexOf(',', 200)],
                    Cells = cs.Count, Ha = Math.Round(cs.Count * heat.CellM * heat.CellM / 10000, 1),
                    HeatPct = Math.Round(cs.Select(c => c.Pct).OrderDescending().Take(4).Average(), 2), GeoPct = Math.Round(cs.Average(c => c.Geo), 1),
                    Pieces = JsonSerializer.Serialize(cs.SelectMany(c => c.Pieces).Distinct().OrderBy(p => p.Due ?? "9").ThenBy(p => p.Id).Select(p => new { id = p.Id, kind = p.Kind, due = p.Due })),
                    Flags = cs.SelectMany(c => c.Flags).Distinct().ToList() is { Count: > 0 } f ? string.Join("|", f) : null,
                    Township = towns.At(mid).FirstOrDefault(), Lat = Math.Round(mid.Y, 5), Lon = Math.Round(mid.X, 5), Shape = Mlas.Geographic(shape),
                });
            }
            // companies MLAS gave only a number for here: take the name from a claim they hold alone anywhere in Ontario (Globex was missed without this)
            foreach (var c in targets.SelectMany(t => t.Clients?.Split(',') ?? []).Distinct().Where(c => !people.Contains(c) && !names.ContainsKey(c)).ToList())
            {
                var ids = (await Mlas.QueryAsync(25, "TENURE_NUMBER_ID", $"HOLDER LIKE '({c})%' AND TENURE_NUMBER_ID NOT LIKE '%-%'", null, false, ct)).Select(x => Mlas.Str(x.Attr, "TENURE_NUMBER_ID")).Where(x => x.All(char.IsDigit)).Take(40).ToList();
                if (ids.Count == 0) continue;
                foreach (var (a, _) in await Mlas.QueryAsync(1, "HOLDER", "TENURE_NUMBER_ID IN (" + string.Join(",", ids.Select(i => $"'{i}'")) + ")", null, false, ct))
                    if (Regex.Match(Regex.Replace(Mlas.Str(a, "HOLDER"), @"\s+", " "), @"^\(100\) ([^()]+)$") is { Success: true } m && PublicGeo.IsCompany(m.Groups[1].Value)) { names[c] = m.Groups[1].Value.Trim(); break; }
            }
            // still no name (leases and patents only, e.g. client 10001303 by Omega and McGarry): the province's exploration plans and permits (layer 24) list their holders by
            // number too, so say which named company it shares them with. A fact off the record, not a claim about who owns whom (2026-12-23 demo walk-through)
            var partners = new Dictionary<string, string>();
            foreach (var c in targets.SelectMany(t => t.Clients?.Split(',') ?? []).Distinct().Where(c => !people.Contains(c) && !names.ContainsKey(c) && c.All(char.IsDigit)).ToList())
            {
                var with = (await Mlas.QueryAsync(24, "TENURE_HOLDER", $"TENURE_HOLDER LIKE '%{c}%'", null, false, ct))
                    .SelectMany(x => Mlas.Str(x.Attr, "TENURE_HOLDER").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                    .Where(o => o != c && !people.Contains(o)).GroupBy(o => o).OrderByDescending(g => g.Count()).Select(g => g.Key).ToList();
                var named = with.Select(o => names.GetValueOrDefault(o)).Where(n => n is not null).Distinct().Take(2).ToList();
                if (named.Count == 0)   // the partner may hold nothing in the belt: its name from the companies list (Admin › Properties)
                    named = await db.Companies.AsNoTracking().Where(x => with.Contains(x.MlasClient!) && x.Type == "company").Select(x => x.Name).Take(2).ToListAsync(ct);
                if (named.Count > 0) partners[c] = string.Join(" and ", named!);
            }
            foreach (var t in targets) t.Holder = t.Open ? null : Who(t.Clients?.Split(',') ?? []);
            string Who(string[] clients)
            {
                if (clients.Length == 0) return "Holder not given in MLAS";
                var l = clients.Select(c => people.Contains(c) ? "An individual" : names.GetValueOrDefault(c) ?? $"Holder shown only by number in MLAS (client {c})" + (partners.TryGetValue(c, out var p) ? $", which shares its exploration permits with {p}" : "")).Distinct().ToList();
                var s = string.Join(" and ", l);
                return s.Length <= 400 ? s : s[..400];
            }

            // ---- how big is each holder across Ontario? (someone small here can be a major elsewhere) ----
            // MLAS takes ~3 s per count: holders already over the limit in the belt aren't asked for, the rest go four at a time
            var inBelt = clientsOf.Values.SelectMany(x => x).GroupBy(x => x).ToDictionary(g => g.Key, g => g.Count());
            var size = new System.Collections.Concurrent.ConcurrentDictionary<string, int>(inBelt.Where(x => x.Value > LargeHolder));
            await Parallel.ForEachAsync(targets.SelectMany(t => t.Clients?.Split(',') ?? []).Distinct().Where(c => !size.ContainsKey(c)).ToList(),
                new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct }, async (c, token) => size[c] = await Mlas.CountAsync(25, $"HOLDER LIKE '%({c})%'", token));
            foreach (var t in targets) t.HolderPieces = (t.Clients?.Split(',') ?? []).Select(c => size[c]).DefaultIfEmpty(0).Max();

            var run = new DealRun
            {
                ProspectRunId = heat.Id, Current = true,
                Note = $"{nHot:N0} hot cells (top {100 - HotPct:0}% of the belt), {hotOpen:N0} of them open to stake. For open ground the net is wider: top {100 - OpenPct:0}%, or top {100 - OpenGeoPct:0}% on geology alone. Left out of the hot cells: {withdrawn:N0} withdrawn, {priv:N0} private land with its mining rights, " +
                       $"{unavailable:N0} the province marks unavailable, {specks:N0} blocks of a single cell. Kept {targets.Count:N0} blocks: {targets.Count(t => t.Open):N0} open, {targets.Count(t => !t.Open):N0} held" +
                       (noHolder > 0 ? $"; {noHolder:N0} tenure pieces in the belt had no holder listed" : "") + ".",
            };
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await db.DealRuns.Where(r => r.Current).ExecuteUpdateAsync(u => u.SetProperty(r => r.Current, false), ct);
            db.DealRuns.Add(run); await db.SaveChangesAsync(ct);
            foreach (var t in targets) t.RunId = run.Id;
            db.DealTargets.AddRange(targets); await db.SaveChangesAsync(ct);
            await db.DealTargets.Where(t => t.RunId != run.Id).ExecuteDeleteAsync(ct);   // old lists go stale fast; only the notes of past runs stay
            await tx.CommitAsync(ct);
            return $"Deal list run {run.Id}, {(DateTime.UtcNow - t0).TotalSeconds:N0} s. {run.Note}";
        }
        finally { Gate.Release(); }
    }

    // ---------- ranking for one set ----------
    public record Part(string What, double Points, int Of);
    public record Ranked(DealTarget T, double Score, List<Part> Why, double? NearKm, string? NearName, bool Small, int DueSoon, string? FirstDue, List<(string Id, string Kind, string? Due)> Pieces,
        double? GroupKm = null, string? GroupName = null, bool Far = true, double FarKm = 10);

    // ---------- the group's whole ground (2026-12-22) ----------
    // Outlines cover only the set's named properties. The group's companies hold more claims than that (and Data/Seed/set-companies.json adds related companies,
    // e.g. Kirkland Lake Discoveries for Ore Group), so "how far from the group" is measured to all their claims, from the holder map's file.
    sealed record SetCompanies(double Far, List<SetCompany> Clients);
    sealed record SetCompany(string Id, string Name);
    static (DateTime Stamp, Dictionary<string, (string Name, List<Geometry> Blocks)> ByClient)? holderCache;

    static async Task<(Dictionary<string, (string Name, List<Geometry> Blocks)> ByClient, SetCompanies Extra)> GroupAsync(IWebHostEnvironment web, string slug, CancellationToken ct)
    {
        var extra = new SetCompanies(10, []);
        var seed = Path.Combine(web.ContentRootPath, "Data", "Seed", "set-companies.json");
        if (File.Exists(seed) && JsonNode.Parse(await File.ReadAllTextAsync(seed, ct))?[slug] is JsonObject o)
            extra = new((double?)o["far"] ?? 10, o["clients"]?.AsArray().Select(c => new SetCompany((string)c!["id"]!, (string?)c["name"] ?? "")).ToList() ?? []);
        var file = Path.Combine(web.ContentRootPath, "App_Data", "claim-holders.json.gz");
        if (!File.Exists(file)) return ([], extra);
        var stamp = File.GetLastWriteTimeUtc(file);
        if (holderCache is not { } hc || hc.Stamp != stamp)
        {
            await using var f = File.OpenRead(file); await using var z = new System.IO.Compression.GZipStream(f, System.IO.Compression.CompressionMode.Decompress);
            var book = (await JsonSerializer.DeserializeAsync<Holders.Book>(z, cancellationToken: ct))!;
            var rd = new NetTopologySuite.IO.WKBReader(NetTopologySuite.NtsGeometryServices.Instance);
            holderCache = hc = (stamp, book.Holders.Where(h => h.Type != "private").ToDictionary(h => h.Id, h => (h.Name, h.Blocks.Select(b => rd.Read(b.Wkb)).ToList())));
        }
        return (hc.ByClient, extra);
    }

    public static async Task<List<Ranked>> RankAsync(AppDbContext db, int runId, int setId, CancellationToken ct = default, IWebHostEnvironment? web = null, string? slug = null)
    {
        var own = await db.HighlightProperties.AsNoTracking().Where(p => p.SetId == setId && !p.IsNeighbour).Select(p => new { p.Name, p.Outline, p.MlasClient }).ToListAsync(ct);
        var ownClients = own.Select(p => new string((p.MlasClient ?? "").Where(char.IsDigit).ToArray())).Where(s => s.Length > 0).ToHashSet();
        var targets = await db.DealTargets.AsNoTracking().Where(t => t.RunId == runId).ToListAsync(ct);
        var ground = own.Where(p => p.Outline is { IsEmpty: false }).Select(p => (p.Name, G: p.Outline!)).ToList();
        // the group: the set's own companies plus related ones; their claims count as the set's ground for the "far" rule
        var group = new List<(string Name, Geometry G)>(ground); double far = 10;
        if (web is not null && slug is not null)
        {
            var (byClient, extra) = await GroupAsync(web, slug, ct); far = extra.Far;
            foreach (var c in extra.Clients) ownClients.Add(c.Id);
            foreach (var c in ownClients) if (byClient.TryGetValue(c, out var h)) group.AddRange(h.Blocks.Select(b => (h.Name, b)));
        }
        var now = DateTime.UtcNow.Date;
        var list = new List<Ranked>();
        foreach (var t in targets)
        {
            if (t.Shape is null || t.HolderPieces > LargeHolder) continue;
            if (t.Clients?.Split(',').Any(ownClients.Contains) == true) continue;                              // the client's own ground
            if (!t.Open && ground.Any(p => p.G.EnvelopeInternal.Intersects(t.Shape.EnvelopeInternal) && p.G.Intersection(t.Shape).Area > t.Shape.Area / 2)) continue;
            var near = ground.Select(p => (p.Name, Km: Mlas.Km(t.Shape, p.G))).OrderBy(x => x.Km).FirstOrDefault();
            double? km = near.Name is null ? null : near.Km;
            var pieces = JsonNode.Parse(t.Pieces)!.AsArray().Select(p => (Id: (string)p!["id"]!, Kind: (string)p["kind"]!, Due: (string?)p["due"])).ToList();
            var dues = pieces.Where(p => p.Due is not null).Select(p => (DateTime.ParseExact(p.Due!, "yyyy-MM-dd", CultureInfo.InvariantCulture) - now).TotalDays).ToList();
            int soon = dues.Count(d => d <= 183), year = dues.Count(d => d <= 365);
            bool small = !t.Open && t.HolderPieces is > 0 and <= SmallHolder;

            var why = new List<Part>
            {
                new($"Heat map: top {Math.Max(0.1, 100 - t.HeatPct):0.#}% of the belt", Math.Round(Math.Max(0, (t.HeatPct - HotPct) / (100 - HotPct) * 30), 1), 30),
                new($"Geology alone: top {Math.Max(1, 100 - t.GeoPct):0}%", Math.Round(Math.Max(0, (t.GeoPct - 50) / 50 * 15), 1), 15),
            };
            if (t.Open) why.Add(new("Open ground: the province lists it as available to stake", 30, 30));
            else
            {
                // share of the block's pieces that come due: one expiring claim in a block of forty isn't a lapsing block
                double due = dues.Count == 0 ? 0 : Math.Round((10.0 * soon + 5.0 * (year - soon)) / pieces.Count, 1);
                double hold = small ? 14 : t.HolderPieces > 0 ? 6 : 0;
                why.Add(new((small ? $"Small holder ({t.HolderPieces} pieces in Ontario)" : t.HolderPieces > 0 ? $"Mid-size holder ({t.HolderPieces} pieces in Ontario)" : "Holder size unknown") +
                    (soon > 0 ? $"; {soon} of {pieces.Count} pieces due within 6 months" : year > 0 ? $"; {year} of {pieces.Count} pieces due within a year" : ""), hold + due, 30));
            }
            why.Add(km is null ? new("No outline for this set's ground yet", 0, 25)
                : new(km < 0.05 ? $"Touches {near.Name}" : $"{km:0.0} km from {near.Name}", km <= 0.5 ? 25 : km <= 2 ? 18 : km <= 5 ? 10 : km <= 10 ? 4 : 0, 25));
            // how far from any of the group's ground (outlines and every claim of its companies); envelopes first, since a company can hold hundreds of blocks
            var env = t.Shape.EnvelopeInternal; double deg = (Math.Max(far, GroupKmMax) + 1) / 70.0;
            var gNear = group.Where(g => g.G.EnvelopeInternal.Distance(env) <= deg).Select(g => (g.Name, Km: Mlas.Km(t.Shape, g.G))).OrderBy(x => x.Km).FirstOrDefault();
            double? gKm = gNear.Name is null ? null : gNear.Km;
            list.Add(new(t, Math.Round(why.Sum(w => w.Points), 1), why, km, near.Name, small, soon, pieces.Select(p => p.Due).OfType<string>().Order().FirstOrDefault(), pieces,
                gKm, gNear.Name, gKm is null || gKm > far, far));
        }
        return list.OrderByDescending(r => r.Score).ThenByDescending(r => r.T.Cells).ThenBy(r => r.T.Id).ToList();
    }

    public static void Map(WebApplication app) =>
        app.MapGet("/api/deals", async (HttpContext h, AppDbContext db, IWebHostEnvironment web) =>
        {
            h.Response.Headers.CacheControl = "private, no-store";
            if (await HighlightSets.CurrentAsync(h, db) is not { } set) return Results.NotFound();
            if (await db.DealRuns.AsNoTracking().Where(r => r.Current).OrderByDescending(r => r.Id).FirstOrDefaultAsync() is not { } run) return Results.NotFound();
            var all = await RankAsync(db, run.Id, set.Id, h.RequestAborted, web, set.Slug);
            return Results.Json(new
            {
                built = run.CreatedUtc, total = all.Count, open = all.Count(r => r.T.Open), far = all.Count(r => r.Far), farKm = all.FirstOrDefault()?.FarKm ?? 10, farMax = GroupKmMax,
                deals = all.Take(150).Select((r, i) => new
                {
                    rank = i + 1, score = r.Score, open = r.T.Open, small = r.Small, due = r.DueSoon > 0, near = r.NearKm is <= 2, holder = r.T.Holder,
                    far = r.Far, groupKm = r.GroupKm is { } gk ? Math.Round(gk, 1) : (double?)null, groupName = r.GroupName,
                    township = r.T.Township, ha = r.T.Ha, lat = r.T.Lat, lon = r.T.Lon, km = r.NearKm is { } k ? Math.Round(k, 1) : (double?)null, nearName = r.NearName, firstDue = r.FirstDue,
                    why = r.Why, flags = r.T.Flags?.Split('|') ?? [], pieces = r.Pieces.Take(12).Select(p => new { p.Id, p.Kind, p.Due }), more = Math.Max(0, r.Pieces.Count - 12),
                    geometry = HighlightSets.GeoJson(r.T.Shape!),
                }),
            });
        }).RequireAuthorization("DataRoom");
}
