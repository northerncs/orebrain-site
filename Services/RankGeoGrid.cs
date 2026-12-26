using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;
using NetTopologySuite.Geometries.Prepared;
using NetTopologySuite.Index.Strtree;
using NetTopologySuite.Operation.Distance;
using OreBrain.Data;

namespace OreBrain.Services;

/// <summary>
/// "What the geology offers" as a map layer (2026-12-25, Graham: "1-5", item 3): while Rank is on, /map can paint each ~1 km square in the geology
/// letter of that very spot, worked out exactly as <see cref="Grading.GeologyAsync"/> does for one point (mines of the family 1-10 km away, host rock,
/// nearest mapped fault, nearest rock contact; same weights and steps), its share against every graded record of the family, then
/// <see cref="RankProperty.GeoLetter"/>. The best family wins. A pin's card takes the best spot inside its ring, so it can read one letter higher.
/// Grading.cs belongs to another session, so its few private helpers are copied here: KEEP THEM ALIKE (Steps, FamilyOf, the rock / fault / contact steps).
/// Made per 1-degree square (100 x 100 cells of 0.01 deg) on first ask, kept in memory only; letters only, no names, scores or weights. Same gate as Rank.
/// </summary>
public static class RankGeoGrid
{
    const int N = 100;   // cells a side in a 1-degree square
    static readonly string[] Keys = ["camp", "rock", "fault", "contact"];
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> Tiles = new();
    static readonly SemaphoreSlim Gate = new(2, 2);
    static (DateTime Built, string? Saved, Scale S)? scale;

    sealed record Scale(Dictionary<string, double> W, double WSum, Dictionary<string, double[]> Theirs, string[] Letters);

    public static void Map(WebApplication app)
    {
        // one 1-degree square: lon/lat = its south-west corner (whole degrees); body = 10,000 letters, row by row from the south, '.' = no bedrock mapped
        app.MapGet("/api/geo/rankgeo", async (int lon, int lat, AppDbContext db, IWebHostEnvironment env, HttpContext h, CancellationToken ct) =>
        {
            if (!RankProperty.Allowed(h.User, env)) return Results.StatusCode(403);
            h.Response.Headers.CacheControl = "private, max-age=600";
            if (lon < -96 || lon > -74 || lat < 41 || lat > 57) return Results.Json(new { g = "" });
            var book = await Grading.LoadAsync(env);
            if (book is null) return Results.Json(new { g = "" });
            var (table, saved) = Grading.Current(env);
            var sc = ScaleFor(book, table, saved);
            if (sc is null) return Results.Json(new { g = "" });
            var key = $"{lon},{lat}|{book.BuiltUtc.Ticks}|{saved}";
            if (Tiles.TryGetValue(key, out var hit)) return Results.Json(new { g = hit });
            await Gate.WaitAsync(ct);
            try
            {
                if (!Tiles.TryGetValue(key, out hit)) { hit = await TileAsync(db, table, sc, lon, lat, ct); if (Tiles.Count > 600) Tiles.Clear(); Tiles[key] = hit; }
                return Results.Json(new { g = hit });
            }
            finally { Gate.Release(); }
        }).RequireAuthorization();
    }

    static Scale? ScaleFor(Grading.Book b, Grading.Table t, string? saved)
    {
        if (scale is { } c && c.Built == b.BuiltUtc && c.Saved == saved) return c.S;
        var w = Keys.ToDictionary(k => k, k => t.Criteria.FirstOrDefault(x => x.Key == k)?.Weight ?? 0);
        var idx = Keys.ToDictionary(k => k, k => Array.IndexOf(b.Keys, k));
        if (w.Values.Sum() <= 0 || idx.Values.Any(i => i < 0)) return null;
        var theirs = Grading.Families.ToDictionary(f => f.Key, f => b.Spots.Where(x => x.Family == f.Key && x.Stop is null)
            .Select(x => Keys.Sum(k => Math.Max(0, x.V[idx[k]]) * w[k]) / w.Values.Sum() * 100).OrderBy(x => x).ToArray());
        var places = Grading.Places(b, t);
        var letters = places.Values.Where(p => p.Under is null).OrderBy(p => p.Rank).Select(p => p.Grade).ToArray();   // as RankProperty.GeoLetter
        if (letters.Length == 0) return null;
        var s = new Scale(w, w.Values.Sum(), theirs, letters);
        scale = (b.BuiltUtc, saved, s);
        return s;
    }

    // ---- copied from Grading.cs (keep alike) ----
    static double Steps(int n) => n == 0 ? 0 : n == 1 ? .4 : n < 5 ? .7 : 1;
    static string? FamilyOf(string? primary)
    {
        var m = (primary ?? "").Split(',', StringSplitOptions.TrimEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
        bool Any(string fam) => Grading.Families.First(f => f.Key == fam).Metals.Any(m.Contains);
        return Any("lithium") ? "lithium" : m.Contains("Silver") && m.Contains("Cobalt") ? "silver" : Any("nickel") ? "nickel" : Any("base") ? "base" : Any("gold") ? "gold" : Any("silver") ? "silver" : null;
    }
    const double Ky = 111.2;
    static double Kx(double lat) => 111.32 * Math.Cos(lat * Math.PI / 180);

    /// <summary>Lon/lat to km on a flat sheet round the square's middle (1.5% stretch across a degree at most, well inside the steps' widths).</summary>
    sealed class ToKm(double lon0, double lat0) : ICoordinateSequenceFilter
    {
        readonly double kx = Kx(lat0);
        public void Filter(CoordinateSequence s, int i) { s.SetX(i, (s.GetX(i) - lon0) * kx); s.SetY(i, (s.GetY(i) - lat0) * Ky); }
        public bool Done => false; public bool GeometryChanged => true;
    }

    static async Task<string> TileAsync(AppDbContext db, Grading.Table t, Scale sc, int lon0, int lat0, CancellationToken ct)
    {
        var gf = NetTopologySuite.NtsGeometryServices.Instance.CreateGeometryFactory(srid: 4326);
        double cLon = lon0 + .5, cLat = lat0 + .5, kx = Kx(cLat);
        var tile = new Envelope(lon0, lon0 + 1, lat0, lat0 + 1);
        var e2 = tile.Copy(); e2.ExpandBy(2 / Kx(lat0 + 1), 2 / Ky);
        var e10 = tile.Copy(); e10.ExpandBy(10 / Kx(lat0 + 1), 10 / Ky);
        var near = Mlas.Geographic(gf.ToGeometry(tile)); var area = Mlas.Geographic(gf.ToGeometry(e2));
        var proj = new ToKm(cLon, cLat);
        Geometry Km(Geometry g) { var k = g.Copy(); k.Apply(proj); return k; }

        var rocks = (await db.OgsBedrocks.AsNoTracking().Where(x => x.Shape != null && x.Shape.Intersects(near)).Select(x => new { x.Shape, x.Group, x.Strat }).ToListAsync(ct))
            .Select(x => (G: Km(x.Shape!), Grp: x.Group == "sediment" && x.Strat != null && x.Strat.Contains("Cobalt Group", StringComparison.OrdinalIgnoreCase) ? "cobalt" : x.Group ?? "other")).ToList();
        if (rocks.Count == 0) return new string('.', N * N);
        var tree = new STRtree<int>();
        for (int i = 0; i < rocks.Count; i++) tree.Insert(rocks[i].G.EnvelopeInternal, i);
        tree.Build();
        var prep = new IPreparedGeometry?[rocks.Count]; var edge = new IndexedFacetDistance?[rocks.Count];
        var faultShapes = await db.OgsFaults.AsNoTracking().Where(x => x.Shape != null && x.Shape.Intersects(area)).Select(x => x.Shape!).ToListAsync(ct);
        var faults = faultShapes.Count == 0 ? null : new IndexedFacetDistance(gf.BuildGeometry(faultShapes.Select(Km)));
        var mines = (await db.MdiOccurrences.AsNoTracking().Where(m => m.Lat >= e10.MinY && m.Lat <= e10.MaxY && m.Lon >= e10.MinX && m.Lon <= e10.MaxX
                && (m.Status == "Producing Mine" || m.Status == "Past Producing Mine" || m.Status == "Deposit")).Select(m => new { m.Primary, m.Lat, m.Lon }).ToListAsync(ct))
            .Select(m => (Fam: FamilyOf(m.Primary), X: (m.Lon - cLon) * kx, Y: (m.Lat - cLat) * Ky)).Where(m => m.Fam is not null).ToList();
        var fams = Grading.Families.Select(f => f.Key).Where(f => sc.Theirs[f].Length > 0).ToArray();
        var minesBy = fams.ToDictionary(f => f, f => mines.Where(m => m.Fam == f).Select(m => (m.X, m.Y)).ToArray());

        var out1 = new char[N * N];
        for (int j = 0; j < N; j++)
        {
            ct.ThrowIfCancellationRequested();
            for (int i = 0; i < N; i++)
            {
                double x = (lon0 + (i + .5) / N - cLon) * kx, y = (lat0 + (j + .5) / N - cLat) * Ky;
                var p = gf.CreatePoint(new Coordinate(x, y));
                int at = -1;
                foreach (var r in tree.Query(new Envelope(x, x, y, y)))
                {
                    prep[r] ??= PreparedGeometryFactory.Prepare(rocks[r].G);
                    if (prep[r]!.Intersects(p)) { at = r; break; }
                }
                if (at < 0) { out1[j * N + i] = '.'; continue; }
                double fk = faults is null ? 99 : Math.Min(99, faults.Distance(p));
                double ck = (edge[at] ??= new IndexedFacetDistance(rocks[at].G)).Distance(p);
                double fv = fk < .5 ? 1 : fk < 1 ? .7 : fk < 2 ? .4 : 0, cv = ck < .25 ? 1 : ck < .75 ? .5 : 0;
                double best = -1;
                foreach (var f in fams)
                {
                    int camp = 0; foreach (var (mx, my) in minesBy[f]) { double d = Math.Sqrt((mx - x) * (mx - x) + (my - y) * (my - y)); if (d > 1 && d <= 10) camp++; }
                    double rv = t.Rocks.TryGetValue(f, out var rt) ? rt.GetValueOrDefault(rocks[at].Grp, .3) : .3;
                    double s = (Steps(camp) * sc.W["camp"] + rv * sc.W["rock"] + fv * sc.W["fault"] + cv * sc.W["contact"]) / sc.WSum * 100;
                    var th = sc.Theirs[f];
                    int lower = Lower(th, s - 1e-9), upto = Lower(th, s + 1e-9);
                    double pct = 100.0 * (lower + (upto - lower) / 2.0) / th.Length;
                    if (pct > best) best = pct;
                }
                int k = Math.Clamp((int)Math.Ceiling((1 - best / 100) * sc.Letters.Length), 1, sc.Letters.Length);
                out1[j * N + i] = sc.Letters[k - 1][0];
            }
        }
        return new string(out1);
    }
    static int Lower(double[] a, double v) { int lo = 0, hi = a.Length; while (lo < hi) { int m = (lo + hi) / 2; if (a[m] < v) lo = m + 1; else hi = m; } return lo; }
}
