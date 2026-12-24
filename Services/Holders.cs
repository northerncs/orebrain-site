using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite;
using NetTopologySuite.Geometries;
using NetTopologySuite.Index.Strtree;
using NetTopologySuite.IO;
using NetTopologySuite.Operation.Buffer;
using NetTopologySuite.Operation.Union;
using NetTopologySuite.Simplify;
using OreBrain.Data;

namespace OreBrain.Services;

/// <summary>
/// "Who holds what" (2026-12-19): every mining claim, lease, patent and licence in Ontario, grouped by holder, with each holder's touching
/// ground joined into one block. Read from the province's public MLAS service (about 435,000 pieces, a few minutes) into one file,
/// App_Data/claim-holders.json.gz - no table, so no migration; build it again from Admin › Public map layers.
/// Names: MLAS layer 25 gives every holder's client number and spells out people only; the claims layer gives names in the same order, so
/// position joins the two. A company with no claims has a number but no name. People are never named (project rule): "Private holder".
/// Ground with several holders goes to the one with the largest share (leases and patents carry no shares: the largest company on it).
/// A click asks MLAS live for the exact pieces at that spot, so the pop-up is never older than the province's own record.
/// </summary>
public static class Holders
{
    public const string SourceKey = "holders";
    const string SourceUrl = "https://ws.lioservices.lrc.gov.on.ca/arcgis2/rest/services/MLAS/mlas_op/MapServer";
    const double Close = 0.00015;   // about 15 m: closes hairline gaps between a holder's own pieces
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(3) };
    static readonly SemaphoreSlim Gate = new(1, 1);
    static readonly GeometryFactory Gf = NtsGeometryServices.Instance.CreateGeometryFactory(srid: 4326);
    static readonly (int Layer, string Kind)[] Kinds = [(1, "claim"), (3, "lease"), (5, "patent"), (4, "licence")];

    // strong, well-separated colours that read on a light map and on satellite; greys are kept for private and unnamed holders
    static readonly string[] Palette = ["#1f77b4", "#e6550d", "#2ca02c", "#9467bd", "#d62728", "#17a2b8", "#c49c00", "#e377c2", "#8c564b", "#3f51b5",
        "#7cb342", "#ad1457", "#00897b", "#f39c12", "#6a3d9a", "#546e00"];

    // Companies with a set colour (2026-12-24, Graham: "match the colours we did in kirklandgold.com"; Agnico blue, Stardust orange,
    // Alamos green, Barrick purple, OMAI not the same as Stardust): the colours in kirklandgold.com's LayerCatalog.csv, copied here.
    // Matched on the start of the MLAS name, case ignored. Every other holder keeps its palette colour.
    static readonly (string Start, string Colour)[] Fixed =
    [
        ("agnico eagle", "#64a8ff"), ("stardust metal", "#fb8c00"), ("barrick gold", "#8e5f91"), ("kirkland lake discoveries", "#e8b923"),
        ("alamos gold", "#a5d6a7"), ("omai gold", "#7e57c2"), ("gravel ridge", "#546e7a"), ("vcc resources", "#29b6f6"),
        ("atacama resources", "#ffab91"), ("lost hope", "#9e9d24"), ("insight exploration", "#f06292"), ("1001291605 ontario", "#8e24aa"),
        ("val-d'or mining", "#2e7d32"), ("ashanti minerals", "#26c6da"), ("northstar gold", "#ce93d8"), ("canadian gold miner", "#ff7043"),
        ("last resort resources", "#d4e157"), ("melba mining", "#d81b60"), ("pelangio", "#1565c0"), ("7247915 canada", "#80cbc4"),
        ("fulcrum envirotech", "#4527a0"), ("goldenfire", "#00695c"), ("boston creek", "#0277bd"), ("ashley gold mines", "#3949ab"),
        ("skead holdings", "#f48fb1"), ("cadillac mines", "#9ccc65"),
    ];
    /// <summary>A holder's colour on the map: its set colour (<see cref="Fixed"/>) if it has one, else the one the book gave it.</summary>
    static string ColourOf(Holder h) =>
        h.Type == "company" && Fixed.FirstOrDefault(f => h.Name.StartsWith(f.Start, StringComparison.OrdinalIgnoreCase)).Colour is { } c ? c : h.Colour;

    // ---------- the file ----------
    public sealed class Holder
    {
        public string Id { get; set; } = "";            // MLAS client number; "people" = every private holder together (never one by one)
        public string Name { get; set; } = "";
        public string Type { get; set; } = "company";   // company / number (a company MLAS gives only by number) / private
        public string Colour { get; set; } = "#888888";
        public Dictionary<string, int> Pieces { get; set; } = [];
        public int Shared { get; set; }                  // pieces held with someone else
        public double Ha { get; set; }
        public int DueSoon { get; set; }                 // claims due within 183 days of the build
        public List<Block> Blocks { get; set; } = [];
    }
    public sealed class Block { public byte[] Wkb { get; set; } = []; public double Ha { get; set; } public double Lat { get; set; } public double Lon { get; set; } }
    public sealed class Book { public DateTime BuiltUtc { get; set; } public int Pieces { get; set; } public List<Holder> Holders { get; set; } = []; }

    static string PathOf(IWebHostEnvironment env) => Path.Combine(env.ContentRootPath, "App_Data", "claim-holders.json.gz");

    // ---------- build ----------
    sealed record Who(string Id, string? Name, double Pct);
    sealed record Piece(string Kind, string? Due, bool Shared, Geometry G);

    public static async Task<string> BuildAsync(AppDbContext db, IWebHostEnvironment env, CancellationToken ct = default)
    {
        if (!await Gate.WaitAsync(0, ct)) return "Claim holders: a build is already running.";
        try
        {
            var t0 = DateTime.UtcNow;
            // who holds each piece, by client number, in MLAS's own order; a name printed here = a person
            var clientsOf = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
            var people = new HashSet<string>();
            foreach (var (id, holder) in await ReadAsync(25, "TENURE_NUMBER_ID,HOLDER", false, (a, _) => (Mlas.Str(a, "TENURE_NUMBER_ID"), Mlas.Str(a, "HOLDER")), ct))
            {
                var list = Clients(holder);
                foreach (var c in list.Where(c => c.Person)) people.Add(c.Id);
                clientsOf[id] = list.Select(c => c.Id).ToArray();
            }
            if (clientsOf.Count < 100_000) throw new InvalidOperationException($"MLAS gave only {clientsOf.Count:N0} holders for all of Ontario; the old map was kept.");

            var names = new Dictionary<string, Dictionary<string, int>>();    // client → names seen (the commonest wins)
            var raw = new List<(string Id, Piece P, List<Who> Who)>();
            foreach (var (layer, kind) in Kinds)
            {
                var fields = layer == 1 ? "TENURE_NUMBER_ID,CLAIM_DUE_DATE,HOLDER" : "TENURE_NUMBER_ID,DISPOSITION_LEGAL_RIGHT_DESC";
                foreach (var r in await ReadAsync(layer, fields, true, (a, rings) => (Id: Mlas.Str(a, "TENURE_NUMBER_ID"), Due: Mlas.Date(a, "CLAIM_DUE_DATE"), Holder: Mlas.Str(a, "HOLDER"),
                             Right: Mlas.Str(a, "DISPOSITION_LEGAL_RIGHT_DESC"), G: Mlas.PolygonFromRings(rings)), ct))
                {
                    if (r.G is null || r.Right.StartsWith("Surface", StringComparison.OrdinalIgnoreCase)) continue;   // surface rights only: not mining ground
                    var ids = clientsOf.GetValueOrDefault(r.Id) ?? [];
                    var shares = Shares(r.Holder);
                    var named = shares.Count == ids.Length;   // same order in both layers (checked on 12,456 joint claims, 2026-12-19)
                    var who = ids.Select((c, i) => new Who(c, named ? shares[i].Name : null, named ? shares[i].Pct : 0)).ToList();
                    foreach (var w in who.Where(w => w.Name is not null && !people.Contains(w.Id)))
                    {
                        var seen = names.TryGetValue(w.Id, out var s) ? s : names[w.Id] = [];
                        seen[w.Name!] = seen.GetValueOrDefault(w.Name!) + 1;
                    }
                    raw.Add((r.Id, new Piece(kind, r.Due, ids.Distinct().Count() > 1, r.G), who));
                }
            }

            // one holder per piece: the largest share, then a company before a person, then whoever holds the most in Ontario
            var size = clientsOf.Values.SelectMany(c => c.Distinct()).GroupBy(c => c).ToDictionary(g => g.Key, g => g.Count());
            var groups = new Dictionary<string, List<Piece>>();
            foreach (var (_, p, who) in raw)
            {
                var lead = who.OrderByDescending(w => w.Pct).ThenBy(w => people.Contains(w.Id)).ThenByDescending(w => size.GetValueOrDefault(w.Id)).FirstOrDefault();
                var key = lead is null ? "none" : people.Contains(lead.Id) ? "p" + lead.Id : lead.Id;
                (groups.TryGetValue(key, out var l) ? l : groups[key] = []).Add(p);
            }

            // each group's touching ground joined up
            var soon = DateTime.UtcNow.AddDays(183).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var made = new System.Collections.Concurrent.ConcurrentBag<(string Key, Holder H)>();
            Parallel.ForEach(groups, new ParallelOptions { CancellationToken = ct, MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount / 2) }, g =>
            {
                var h = new Holder
                {
                    Id = g.Key, Pieces = g.Value.GroupBy(p => p.Kind).ToDictionary(x => x.Key, x => x.Count()), Shared = g.Value.Count(p => p.Shared),
                    DueSoon = g.Value.Count(p => p.Due is not null && string.CompareOrdinal(p.Due, soon) <= 0),
                };
                foreach (var b in Join(g.Value.Select(p => p.G)))
                {
                    var at = b.InteriorPoint;
                    h.Blocks.Add(new Block { Wkb = new WKBWriter().Write(b), Ha = Math.Round(Ha(b), 1), Lat = Math.Round(at.Y, 5), Lon = Math.Round(at.X, 5) });
                }
                h.Blocks = h.Blocks.OrderByDescending(b => b.Ha).ToList();
                h.Ha = Math.Round(h.Blocks.Sum(b => b.Ha));
                made.Add((g.Key, h));
            });

            var book = new Book { BuiltUtc = DateTime.UtcNow, Pieces = raw.Count };
            // people: joined person by person (so two neighbours stay two blocks), then kept as one entry so nothing in the file tells them apart
            var priv = new Holder { Id = "people", Name = "Private holder", Type = "private", Colour = "#6b7280" };
            foreach (var (key, h) in made)
            {
                if (key == "none") { h.Name = "Holder not given"; h.Type = "number"; h.Colour = "#9aa3ad"; book.Holders.Add(h); continue; }
                if (key[0] == 'p')
                {
                    foreach (var (k, n) in h.Pieces) priv.Pieces[k] = priv.Pieces.GetValueOrDefault(k) + n;
                    priv.Shared += h.Shared; priv.DueSoon += h.DueSoon; priv.Ha += h.Ha; priv.Blocks.AddRange(h.Blocks);
                    continue;
                }
                var name = names.TryGetValue(key, out var seen) ? seen.OrderByDescending(x => x.Value).ThenBy(x => x.Key, StringComparer.Ordinal).First().Key : null;
                h.Name = name is null ? $"Company no. {key}" : Tidy(name);
                h.Type = name is null ? "number" : "company";
                book.Holders.Add(h);
            }
            book.Holders = book.Holders.OrderByDescending(h => h.Ha).ToList();
            Paint(book.Holders);
            if (priv.Blocks.Count > 0) { priv.Blocks = priv.Blocks.OrderByDescending(b => b.Ha).ToList(); book.Holders.Add(priv); }

            // swap the file in one step, so a half-written one is never served
            var path = PathOf(env);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await using (var f = File.Create(path + ".new"))
            await using (var z = new GZipStream(f, CompressionLevel.Optimal)) await JsonSerializer.SerializeAsync(z, book, cancellationToken: ct);
            File.Move(path + ".new", path, true);

            var src = await db.GeoSources.FirstOrDefaultAsync(s => s.Key == SourceKey, ct) ?? db.GeoSources.Add(new GeoSource { Key = SourceKey }).Entity;
            src.Name = "Ontario mining claims, leases, patents and licences (MLAS), joined up by holder"; src.Url = SourceUrl;
            src.Publisher = "Ontario Ministry of Mines, Mining Lands Administration System"; src.Licence = PublicGeo.Crown + "; MLAS terms not checked yet";
            src.RetrievedUtc = DateTime.UtcNow; src.Rows = raw.Count;
            src.Note = "Grouped by MLAS client number; private people are not named.";
            await db.SaveChangesAsync(ct);
            return $"Claim holders: {raw.Count:N0} pieces, {book.Holders.Count(h => h.Type == "company"):N0} named companies, {book.Holders.Count(h => h.Type == "number"):N0} shown by number, " +
                   $"{book.Holders.Sum(h => h.Blocks.Count):N0} blocks, {(DateTime.UtcNow - t0).TotalSeconds:N0} s.";
        }
        finally { Gate.Release(); }
    }

    /// <summary>"(400249)   , (10011462) Peter T ..." → client numbers in order; Person = MLAS printed a name after the number.</summary>
    internal static List<(string Id, bool Person)> Clients(string holder) =>
        Regex.Matches(holder, @"\((\d{4,})\)([^()]*)").Select(m => (m.Groups[1].Value, m.Groups[2].Value.Any(char.IsLetter))).ToList();

    /// <summary>"(75) NIO-STAR CORP., (25) 3Dogz NSR Ltd." → shares and names in order.</summary>
    internal static List<(double Pct, string Name)> Shares(string holder) =>
        Regex.Matches(Regex.Replace(holder, @"\s+", " "), @"\(([\d.]+)\) (.*?)(?=, \([\d.]+\) |$)")
            .Select(m => (double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 0, m.Groups[2].Value.Trim())).ToList();

    /// <summary>MLAS names come in capitals or as typed: "AGNICO EAGLE MINES LIMITED" → "Agnico Eagle Mines Limited"; a name given twice
    /// (English and French) is kept once.</summary>
    internal static string Tidy(string s)
    {
        s = Regex.Replace(s, @"\s+", " ").Trim();
        if (Regex.Match(s, @"^(.+? LIMITED) .+ LIMIT[EÉ]E$", RegexOptions.IgnoreCase) is { Success: true } two) s = two.Groups[1].Value;
        if (s.Any(char.IsLower)) return s;
        return Regex.Replace(s, @"[\p{L}\p{N}']+", m =>
        {
            var w = m.Value;
            if (w is "ULC" or "LLC" or "LP" or "GP" or "IAMGOLD" or "USA" or "II" or "III") return w;
            if (w is "LTD" or "MFG" or "MTN" or "ST" or "MT") return w[0] + w[1..].ToLowerInvariant();
            if (w is "OF" or "AND" or "THE" && m.Index > 0) return w.ToLowerInvariant();
            if (w.Length <= 4 && w.All(char.IsLetter) && !w.Any(c => "AEIOUY".Contains(c))) return w;   // GFG, FNX, VCC
            return w[0] + w[1..].ToLowerInvariant();
        });
    }

    /// <summary>Touching pieces → whole blocks (hairline gaps closed).</summary>
    static IEnumerable<Polygon> Join(IEnumerable<Geometry> pieces)
    {
        var list = pieces.Where(g => !g.IsEmpty).Select(g => g.IsValid ? g : g.Buffer(0)).ToList();
        if (list.Count == 0) return [];
        var mitre = new BufferParameters { JoinStyle = JoinStyle.Mitre, MitreLimit = 3, EndCapStyle = EndCapStyle.Flat };
        Geometry u;
        try { u = BufferOp.Buffer(BufferOp.Buffer(UnaryUnionOp.Union(list), Close, mitre), -Close, mitre); }
        catch (TopologyException) { u = UnaryUnionOp.Union(list.Select(g => g.Buffer(0.000001)).ToList()); }
        return Enumerable.Range(0, u.NumGeometries).Select(u.GetGeometryN).OfType<Polygon>().Where(p => !p.IsEmpty && p.Area > 1e-8).ToList();
    }

    static double Ha(Geometry g) => g.Area * 110.57 * 111.32 * Math.Cos(g.EnvelopeInternal.Centre.Y * Math.PI / 180) * 100;

    /// <summary>Largest holder first, each takes the palette colour with the least of it already nearby (within about 15 km).</summary>
    static void Paint(List<Holder> holders)
    {
        var tree = new Quad();
        foreach (var h in holders)
        {
            if (h.Type == "number") { h.Colour = "#9aa3ad"; }   // no name: neutral
            else
            {
                var near = new double[Palette.Length];
                foreach (var b in h.Blocks.Take(60))
                    foreach (var (c, ha, dist) in tree.Near(b.Lon, b.Lat)) near[c] += Math.Sqrt(ha) / (1 + dist * 20);
                var start = (int)(uint.Parse(h.Id[^Math.Min(6, h.Id.Length)..]) % Palette.Length);
                var best = Enumerable.Range(0, Palette.Length).Select(i => (start + i) % Palette.Length).OrderBy(i => near[i]).First();
                h.Colour = Palette[best];
                foreach (var b in h.Blocks) tree.Add(b.Lon, b.Lat, best, b.Ha);
            }
        }
    }
    sealed class Quad   // a coarse lat/lon grid is enough for "what colours are nearby"
    {
        readonly Dictionary<(int, int), List<(double X, double Y, int C, double Ha)>> cells = [];
        static (int, int) K(double x, double y) => ((int)Math.Floor(x * 4), (int)Math.Floor(y * 5));
        public void Add(double x, double y, int c, double ha) => (cells.TryGetValue(K(x, y), out var l) ? l : cells[K(x, y)] = []).Add((x, y, c, ha));
        public IEnumerable<(int C, double Ha, double Dist)> Near(double x, double y)
        {
            var (cx, cy) = K(x, y);
            for (var i = cx - 1; i <= cx + 1; i++) for (var j = cy - 1; j <= cy + 1; j++)
                if (cells.TryGetValue((i, j), out var l)) foreach (var v in l) yield return (v.C, v.Ha, Math.Sqrt((v.X - x) * (v.X - x) * .45 + (v.Y - y) * (v.Y - y)));
        }
    }

    /// <summary>Every row of a layer, by ranges of its own row numbers, three requests at a time (deep page offsets are slow there).</summary>
    internal static async Task<List<T>> ReadAsync<T>(int layer, string fields, bool geometry, Func<System.Text.Json.Nodes.JsonObject, List<List<double[]>>, T> pick, CancellationToken ct)
    {
        int[] ids = [];
        for (var attempt = 1; ; attempt++)
            try
            {
                using var res = await Http.PostAsync($"{SourceUrl}/{layer}/query", new FormUrlEncodedContent(new Dictionary<string, string> { ["where"] = "1=1", ["returnIdsOnly"] = "true", ["f"] = "json" }), ct);
                res.EnsureSuccessStatusCode();
                using var d = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
                ids = d.RootElement.GetProperty("objectIds").EnumerateArray().Select(x => x.GetInt32()).Order().ToArray();
                break;
            }
            catch (Exception) when (attempt < 3 && !ct.IsCancellationRequested) { await Task.Delay(5000, ct); }
        var chunks = ids.Chunk(1000).ToList();
        var got = new List<T>[chunks.Count];
        await Parallel.ForEachAsync(Enumerable.Range(0, chunks.Count), new ParallelOptions { MaxDegreeOfParallelism = 3, CancellationToken = ct }, async (i, token) =>
            got[i] = (await Mlas.QueryAsync(layer, fields, $"OBJECTID >= {chunks[i][0]} AND OBJECTID <= {chunks[i][^1]}", null, geometry, token)).Select(x => pick(x.Attr, x.Rings)).ToList());
        var all = got.SelectMany(x => x).ToList();
        if (all.Count < ids.Length * 0.98) throw new InvalidOperationException($"MLAS layer {layer} gave {all.Count:N0} of {ids.Length:N0} rows; the old map was kept.");
        return all;
    }

    // ---------- serving ----------
    sealed record Shape(int Holder, int No, Polygon G, double Ha, double Lat, double Lon);
    sealed class Loaded(Book book, STRtree<Shape> tree, string key)
    {
        public Book Book = book; public STRtree<Shape> Tree = tree; public string Key = key;
        public readonly System.Collections.Concurrent.ConcurrentDictionary<(int H, int No, int Z), string> Coords = new();
    }
    static Loaded? loaded;
    static readonly SemaphoreSlim LoadGate = new(1, 1);
    static IServiceScopeFactory? scopes;

    // ---------- hand-set owners (2026-12-23, Graham: "kirkland gold on all maps as a unit") ----------
    // A property saved in Admin › Properties › Edit under a company MLAS doesn't list (Company.Type "manual", e.g. Kirkland Gold for Eby-Otto)
    // is drawn as that company: one holder, its outline cut out of whoever MLAS names under it. Read from the DB at most once a minute.
    sealed record Hand(int CompanyId, string Company, string Property, string? Claims, Geometry Outline, double Ha);
    static (DateTime At, string Key, List<Hand> Rows) hand = (DateTime.MinValue, "", []);

    static async Task<(string Key, List<Hand> Rows)> HandAsync()
    {
        if (scopes is null || DateTime.UtcNow - hand.At < TimeSpan.FromMinutes(1)) return (hand.Key, hand.Rows);
        try
        {
            using var s = scopes.CreateScope();
            var db = s.ServiceProvider.GetRequiredService<AppDbContext>();
            var rows = (await db.Properties.AsNoTracking().Where(p => p.Outline != null && p.Company != null && p.Company.Type == "manual")
                    .Select(p => new { p.Id, p.CompanyId, Co = p.Company!.Name, p.Name, p.Claims, p.Outline, p.Ha, p.PackUtc }).ToListAsync())
                .OrderBy(p => p.Id).ToList();
            var key = string.Join(";", rows.Select(p => $"{p.Id}:{p.CompanyId}:{p.PackUtc?.Ticks}:{p.Ha}"));
            hand = (DateTime.UtcNow, key, rows.Select(p => new Hand(p.CompanyId!.Value, p.Co, p.Name, p.Claims, p.Outline!, p.Ha)).ToList());
        }
        catch (Exception) { hand = (DateTime.UtcNow, hand.Key, hand.Rows); }   // keep the last answer when the DB is busy
        return (hand.Key, hand.Rows);
    }

    static async Task<Loaded?> LoadAsync(IWebHostEnvironment env)
    {
        var path = PathOf(env);
        if (!File.Exists(path)) return null;
        var (handKey, hands) = await HandAsync();
        var key = File.GetLastWriteTimeUtc(path).Ticks + "|" + handKey;
        if (loaded is { } l && l.Key == key) return l;
        await LoadGate.WaitAsync();
        try
        {
            if (loaded is { } l2 && l2.Key == key) return l2;
            await using var f = File.OpenRead(path);
            await using var z = new GZipStream(f, CompressionMode.Decompress);
            var book = (await JsonSerializer.DeserializeAsync<Book>(z))!;
            var shapes = new List<Shape>();
            var rd = new WKBReader(NtsGeometryServices.Instance);
            for (var i = 0; i < book.Holders.Count; i++)
                for (var k = 0; k < book.Holders[i].Blocks.Count; k++)
                {
                    var b = book.Holders[i].Blocks[k];
                    var g = (Polygon)rd.Read(b.Wkb); b.Wkb = [];
                    shapes.Add(new Shape(i, k, g, b.Ha, b.Lat, b.Lon));
                }
            foreach (var co in hands.GroupBy(x => x.CompanyId))
                shapes = AddHand(book, shapes, co.ToList());
            var tree = new STRtree<Shape>();
            foreach (var s in shapes) tree.Insert(s.G.EnvelopeInternal, s);
            tree.Build();
            return loaded = new Loaded(book, tree, key);
        }
        finally { LoadGate.Release(); }
    }

    static string HandKind(string t) => t.StartsWith("LEA", StringComparison.OrdinalIgnoreCase) ? "lease" : t.StartsWith("PAT", StringComparison.OrdinalIgnoreCase) ? "patent"
        : t.StartsWith("MLO", StringComparison.OrdinalIgnoreCase) ? "licence" : "claim";
    static IEnumerable<string> HandTokens(string? claims) => (claims ?? "").Split([',', ' ', ';', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries);

    /// <summary>"Kirkland Gold – Eby-Otto" for each piece (kind|digits) on a hand-set property: the claim card adds "Part of ..." under what MLAS says.</summary>
    static async Task<Dictionary<string, string>> HandPartsAsync()
    {
        var d = new Dictionary<string, string>();
        foreach (var p in (await HandAsync()).Rows)
            foreach (var t in HandTokens(p.Claims))
                d.TryAdd(HandKind(t) + "|" + new string(t.Where(char.IsDigit).ToArray()), p.Company + " – " + p.Property);
        return d;
    }

    /// <summary>One holder for a hand-set company: its properties' outlines as blocks, cut out of every other holder's blocks under them.</summary>
    static List<Shape> AddHand(Book book, List<Shape> shapes, List<Hand> props)
    {
        var polys = props.SelectMany(p => p.Outline is MultiPolygon m ? m.Geometries.OfType<Polygon>() : p.Outline is Polygon q ? [q] : Enumerable.Empty<Polygon>())
            .Where(p => !p.IsEmpty).Select(p => (Polygon)p.Copy()).ToList();
        if (polys.Count == 0) return shapes;
        foreach (var p in polys) p.SRID = 0;
        var area = NetTopologySuite.Operation.OverlayNG.OverlayNGRobust.Union(polys.Cast<Geometry>().ToList());
        var env = area.EnvelopeInternal;
        var tokens = props.SelectMany(p => HandTokens(p.Claims)).Distinct().ToList();
        var h = new Holder
        {
            Id = "hand-" + props[0].CompanyId, Name = props[0].Company, Type = "company", Colour = "#e3b23c",
            Pieces = tokens.GroupBy(HandKind).ToDictionary(g => g.Key, g => g.Count()), Ha = Math.Round(props.Sum(p => p.Ha), 1),
        };
        var hi = book.Holders.Count;
        book.Holders.Add(h);
        var outShapes = new List<Shape>(shapes.Count + polys.Count);
        foreach (var s in shapes)
        {
            if (!s.G.EnvelopeInternal.Intersects(env) || !s.G.Intersects(area)) { outShapes.Add(s); continue; }
            Geometry rest;
            try { rest = NetTopologySuite.Operation.OverlayNG.OverlayNGRobust.Overlay(s.G, area, NetTopologySuite.Operation.Overlay.SpatialFunction.Difference); }
            catch (Exception) { outShapes.Add(s); continue; }   // a sliver MLAS drew badly: leave that block whole
            var parts = Enumerable.Range(0, rest.NumGeometries).Select(rest.GetGeometryN).OfType<Polygon>().Where(p => !p.IsEmpty && p.Area > s.G.Area * 0.002).ToList();
            for (var j = 0; j < parts.Count; j++)
                outShapes.Add(s with { No = s.No + 1_000_000 * (j + 1), G = parts[j], Ha = Math.Round(s.Ha * parts[j].Area / s.G.Area, 1) });
        }
        for (var k = 0; k < polys.Count; k++)
        {
            var p = polys[k]; var c = p.InteriorPoint;
            var ha = Math.Round(h.Ha * p.Area / polys.Sum(x => x.Area), 1);
            h.Blocks.Add(new Block { Ha = ha, Lat = Math.Round(c.Y, 5), Lon = Math.Round(c.X, 5) });
            outShapes.Add(new Shape(hi, k, p, ha, c.Y, c.X));
        }
        return outShapes;
    }

    static string F(double v) => Math.Round(v, 5).ToString(CultureInfo.InvariantCulture);
    static string Coords(Geometry g)
    {
        static string Line(Coordinate[] cs) => "[" + string.Join(",", cs.Select(c => $"[{F(c.X)},{F(c.Y)}]")) + "]";
        static string Poly(Polygon p) => "[" + string.Join(",", new[] { Line(p.Shell.Coordinates) }.Concat(p.Holes.Select(h => Line(h.Coordinates)))) + "]";
        return g switch
        {
            Polygon { IsEmpty: false } p => $"{{\"type\":\"Polygon\",\"coordinates\":{Poly(p)}}}",
            MultiPolygon { IsEmpty: false } m => $"{{\"type\":\"MultiPolygon\",\"coordinates\":[{string.Join(",", m.Geometries.OfType<Polygon>().Select(Poly))}]}}",
            _ => "",
        };
    }

    public static void Map(WebApplication app)
    {
        scopes = app.Services.GetRequiredService<IServiceScopeFactory>();
        // every holder's totals, biggest first (names, colours, pieces) - the map keeps this for its list and search
        app.MapGet("/api/geo/holders/list", async (IWebHostEnvironment env, HttpContext h) =>
        {
            if (await LoadAsync(env) is not { } d) return Results.NoContent();
            h.Response.Headers.CacheControl = "private, no-cache";
            return Results.Json(new
            {
                built = d.Book.BuiltUtc, pieces = d.Book.Pieces,
                holders = d.Book.Holders.Select((x, i) => new { i, name = x.Name, type = x.Type, colour = ColourOf(x), ha = x.Ha, pieces = x.Pieces, shared = x.Shared, due = x.DueSoon, blocks = x.Blocks.Count,
                    box = x.Type == "private" || x.Blocks.Count == 0 ? null : Box(x.Blocks) }),
            });
        }).RequireAuthorization("DataRoom");

        // the blocks in a box: largest first so small ground is drawn on top; pieces under about 3 pixels are left out
        app.MapGet("/api/geo/holders", async (string? bbox, int? z, IWebHostEnvironment env, HttpContext h) =>
        {
            var b = (bbox ?? "").Split(',').Select(v => double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ? x : double.NaN).ToArray();
            if (b.Length != 4 || b.Any(double.IsNaN)) return Results.BadRequest("bbox=w,s,e,n");
            if (await LoadAsync(env) is not { } d) return Results.NoContent();
            var zoom = Math.Clamp(z ?? 6, 4, 14);
            var px = 360.0 / (256 * Math.Pow(2, zoom));
            const int cap = 8000;
            var found = d.Tree.Query(new Envelope(b[0], b[2], b[1], b[3])).Where(s => Math.Max(s.G.EnvelopeInternal.Width, s.G.EnvelopeInternal.Height) >= px * 3)
                .OrderByDescending(s => s.Ha).Take(cap + 1).ToList();
            var sb = new StringBuilder("{\"type\":\"FeatureCollection\",\"features\":[");
            var n = 0;
            foreach (var s in found.Take(cap))
            {
                var c = d.Coords.GetOrAdd((s.Holder, s.No, zoom), _ => Coords(zoom >= 13 ? s.G : TopologyPreservingSimplifier.Simplify(s.G, px * 0.7)));
                if (c.Length == 0) continue;
                if (n++ > 0) sb.Append(',');
                sb.Append($"{{\"type\":\"Feature\",\"properties\":{{\"h\":{s.Holder},\"ha\":{s.Ha.ToString(CultureInfo.InvariantCulture)},\"at\":[{F(s.Lat)},{F(s.Lon)}]}},\"geometry\":{c}}}");
            }
            sb.Append("],\"capped\":").Append(found.Count > cap ? "true" : "false").Append('}');
            h.Response.Headers.CacheControl = "private, max-age=600";
            return Results.Text(sb.ToString(), "application/json");
        }).RequireAuthorization("DataRoom");

        // what MLAS says right now at one spot (people are never named)
        app.MapGet("/api/geo/holders/at", async (double lat, double lon, CancellationToken ct) =>
        {
            if (lat is < 41 or > 57.5 || lon is < -96 or > -73) return Results.BadRequest();
            var spot = new Envelope(lon - 1e-6, lon + 1e-6, lat - 1e-6, lat + 1e-6);
            try { return Results.Json(new { read = DateTime.UtcNow, pieces = (await PiecesAsync("1=1", spot, false, ct)).Select(p => p.Row) }); }
            catch (Exception) when (!ct.IsCancellationRequested) { return Results.StatusCode(StatusCodes.Status502BadGateway); }
        }).RequireAuthorization("DataRoom");
    }

    /// <summary>A piece of tenure as MLAS has it right now: Row = what /api/geo/holders/at sends (people never named), G = its outline when asked for.</summary>
    internal sealed record Live(string Id, string Kind, object Row, Geometry? G);

    /// <summary>The claims, leases, patents and licences that match a filter and/or touch a box, with their holders (people shown as "Private holder").
    /// Used by the map's click and by "Rank my property". Throws when MLAS can't be reached.</summary>
    internal static async Task<List<Live>> PiecesAsync(string where, Envelope? box, bool outlines, CancellationToken ct, IWebHostEnvironment? env = null)
    {
        if (env is not null) await LoadAsync(env);   // company names for those MLAS gives by number only
        var rows = Kinds.Select(k => (k.Kind, Rows: Mlas.QueryAsync(k.Layer, k.Layer == 1 ? "TENURE_NUMBER_ID,CLAIM_DUE_DATE,TENURE_STATUS_DESC,HOLDER" : "TENURE_NUMBER_ID,AREA_IN_HECTARES,DISPOSITION_LEGAL_RIGHT_DESC", where, box, outlines, ct))).ToList();
        await Task.WhenAll(rows.Select(r => (Task)r.Rows));
        // the holders' client numbers (layer 25) by the ids just found: MLAS answers an error for a box over this table once it holds a few hundred rows
        var ids = rows.SelectMany(r => r.Rows.Result).Select(x => Mlas.Str(x.Attr, "TENURE_NUMBER_ID")).Where(i => i.Length > 0).Distinct().ToList();
        var whoRows = new List<(System.Text.Json.Nodes.JsonObject Attr, List<List<double[]>> Rings)>();
        foreach (var chunk in ids.Chunk(150))
            whoRows.AddRange(await Mlas.QueryAsync(25, "TENURE_NUMBER_ID,HOLDER", "TENURE_NUMBER_ID IN (" + string.Join(",", chunk.Select(i => "'" + i.Replace("'", "") + "'")) + ")", null, false, ct));
        var clients = whoRows.GroupBy(r => Mlas.Str(r.Attr, "TENURE_NUMBER_ID")).ToDictionary(g => g.Key, g => Clients(Mlas.Str(g.First().Attr, "HOLDER")));
        var book = loaded?.Book.Holders.Where(x => x.Type == "company" && !x.Id.StartsWith("hand-")).ToDictionary(x => x.Id, x => x.Name) ?? [];
        var parts = await HandPartsAsync();
        return rows.SelectMany(r => r.Rows.Result.Select(x =>
        {
            var id = Mlas.Str(x.Attr, "TENURE_NUMBER_ID");
            var cl = clients.GetValueOrDefault(id) ?? [];
            var shares = Shares(Mlas.Str(x.Attr, "HOLDER"));
            var named = shares.Count == cl.Count;
            var holders = cl.Select((c, i) => new { name = c.Person ? "Private holder" : named ? Tidy(shares[i].Name) : book.GetValueOrDefault(c.Id) ?? $"Company no. {c.Id}", pct = named ? shares[i].Pct : (double?)null }).ToList();
            return new Live(id, r.Kind, new { id, kind = r.Kind, due = Mlas.Date(x.Attr, "CLAIM_DUE_DATE"), status = Mlas.Str(x.Attr, "TENURE_STATUS_DESC"), right = Mlas.Str(x.Attr, "DISPOSITION_LEGAL_RIGHT_DESC"), holders,
                part = parts.GetValueOrDefault(r.Kind + "|" + new string(id.Where(char.IsDigit).ToArray())) },
                outlines ? Mlas.PolygonFromRings(x.Rings) : null);
        })).ToList();
    }

    static double[] Box(List<Block> blocks) => [blocks.Min(b => b.Lat), blocks.Min(b => b.Lon), blocks.Max(b => b.Lat), blocks.Max(b => b.Lon)];
}
