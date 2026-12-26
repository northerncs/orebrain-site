using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;
using OreBrain.Data;

namespace OreBrain.Services;

/// <summary>
/// Real ground in 3D under a property of the set that is on (2026-12-19; idea and Ontario services from kirklandgold.com's Terrain.cs,
/// rewritten for any property in Ontario: the UTM zone follows the property, so zones 15-18 all work). Page: Pages/Map/ThreeD.cshtml.
///   GET /api/3d/scene?p=name       the box, outlines of the set's ground in it, and the drill holes
///   GET /api/3d/ground?p=name      heights: uint16 decimetres, rows from the north, 0 = none; one more uint16 at the end = % LiDAR
///   GET /api/3d/photo/{n}?p=name   aerial photo n (PhotoServices), 404 where that service has no picture
///   GET /api/3d/ready?box=w,s,e,n  { ground }: is that box's ground in the cache yet (no Ontario call)
/// Ground: Ontario LiDAR DTM where flown, gaps from the Provincial DEM (30 m). © King's Printer for Ontario (Ontario GeoHub / LIO).
/// The box comes from the property, or from a drawn box (?box=, checked and capped at 10 km a side by ParseBox), never a free size, and each answer is kept in App_Data/terrain-cache (not in git), so
/// Ontario is asked once per property. A changed outline gives a new box and a new fetch.
/// </summary>
public static class Terrain
{
    const string Base = "https://ws.geoservices.lrc.gov.on.ca/arcgis5/rest/services/";
    const string Dtm = "Elevation/Ontario_DTM_LidarDerived", Dem = "Elevation/Ontario_Provincial_DEM";
    // natural-colour services only (FRI T2 and the per-zone FRI ones are infrared), sharpest first; the page fills each one's gaps from the next.
    // Finest = metres per pixel: asked for anything finer, the service answers all black instead of an error (tested 2026-12-19, tiles don't help).
    static readonly (string Name, double Finest)[] PhotoServices =
        [("AerialImagery/GEO_Imagery_Data_Service_2013to2017", 5), ("AerialImagery/GEO_Imagery_Data_Service_2018to2022", 7), ("AerialImagery/FRI_Imagery_T1", 40)];
    const int GroundSide = 1600, MaxHoles = 8000;

    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(4) };
    static readonly ConcurrentDictionary<string, SemaphoreSlim> Gates = new();

    /// <summary>A property's 3D area in its own UTM zone (NAD83), metres.</summary>
    public sealed record Area(int Zone, double E0, double N0, double Cell, int Cols, int Rows)
    {
        public double E1 => E0 + (Cols - 1) * Cell;
        public double N1 => N0 + (Rows - 1) * Cell;
        public int Epsg => 26900 + Zone;
        public string Key => string.Create(CultureInfo.InvariantCulture, $"{Zone}|{E0}|{N0}|{Cell}|{Cols}|{Rows}");
    }

    /// <summary>Latitude / longitude to UTM (NAD83; Krüger series, better than a millimetre inside a zone). The page has the same sum in JavaScript.</summary>
    public static (double E, double N) Utm(double lat, double lon, int zone)
    {
        const double a = 6378137.0, f = 1 / 298.257222101, n = f / (2 - f);
        double A = a / (1 + n) * (1 + n * n / 4 + n * n * n * n / 64);
        double[] al = [n / 2 - 2 * n * n / 3 + 5 * n * n * n / 16, 13 * n * n / 48 - 3 * n * n * n / 5, 61 * n * n * n / 240];
        double p = lat * Math.PI / 180, l = (lon - (zone * 6 - 183)) * Math.PI / 180, e = 2 * Math.Sqrt(n) / (1 + n);
        var t = Math.Sinh(Math.Atanh(Math.Sin(p)) - e * Math.Atanh(e * Math.Sin(p)));
        double x = Math.Atan2(t, Math.Cos(l)), y = Math.Atanh(Math.Sin(l) / Math.Sqrt(1 + t * t)), E = y, N = x;
        for (var j = 1; j <= 3; j++) { E += al[j - 1] * Math.Cos(2 * j * x) * Math.Sinh(2 * j * y); N += al[j - 1] * Math.Sin(2 * j * x) * Math.Cosh(2 * j * y); }
        return (500000 + 0.9996 * A * E, 0.9996 * A * N);
    }

    /// <summary>The box round an outline: 8% (at least 500 m) of room on each side, at least 3 km across, on square cells of 2 m or more.</summary>
    public static Area AreaOf(Geometry outline)
    {
        var env = outline.EnvelopeInternal;
        var zone = (int)Math.Floor((env.Centre.X + 180) / 6) + 1;
        var pts = outline.Coordinates.Select(c => Utm(c.Y, c.X, zone)).ToList();
        double e0 = pts.Min(p => p.E), e1 = pts.Max(p => p.E), n0 = pts.Min(p => p.N), n1 = pts.Max(p => p.N);
        var pad = Math.Max(500, Math.Max(e1 - e0, n1 - n0) * 0.08);
        double w = Math.Max(3000, e1 - e0 + 2 * pad), h = Math.Max(3000, n1 - n0 + 2 * pad);
        var cell = Math.Max(2, Math.Ceiling(Math.Max(w, h) / (GroundSide - 1) * 10) / 10);
        return new Area(zone, Math.Round((e0 + e1 - w) / 2), Math.Round((n0 + n1 - h) / 2), cell, (int)Math.Ceiling(w / cell) + 1, (int)Math.Ceiling(h / cell) + 1);
    }

    /// <summary>What the 3D view shows: a property of the set that is on (?p=name), or a box drawn on /map or taken from a best target
    /// (?box=west,south,east,north). Either way the set's outlines and colours come with it.</summary>
    sealed record Spot(HighlightSet Set, Geometry Outline, string Name, int Id);

    /// <summary>Largest side of a drawn box, km. Bigger would ask the province for a lot of ground at a coarse cell; the page says so.</summary>
    public const double MaxBoxKm = 10;

    /// <summary>A drawn box, checked: four numbers inside Ontario, 200 m to <see cref="MaxBoxKm"/> km a side. Rounded to 0.001 degrees (about
    /// 100 m) so the same box drawn twice uses the same cached ground.</summary>
    public static double[]? ParseBox(string? box)
    {
        var v = (box ?? "").Split(',').Select(x => double.TryParse(x, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? Math.Round(d, 3) : double.NaN).ToArray();
        if (v.Length != 4 || v.Any(double.IsNaN)) return null;
        double w = v[0], s = v[1], e = v[2], n = v[3];
        if (w >= e || s >= n || s < 41.5 || n > 57 || w < -95.5 || e > -74) return null;
        double km = 111.2, wide = (e - w) * km * Math.Cos((s + n) / 2 * Math.PI / 180), tall = (n - s) * km;
        return wide < 0.2 || tall < 0.2 || wide > MaxBoxKm * 1.02 || tall > MaxBoxKm * 1.02 ? null : v;
    }

    static readonly GeometryFactory Wgs84 = new(new PrecisionModel(), 4326);
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (DateTime At, object Body)> GoldCache = new();   // /api/3d/gold, 30 min

    static async Task<Spot?> Find(HttpContext h, AppDbContext db, string? name, string? box)
    {
        if (await HighlightSets.CurrentAsync(h, db) is not { } set) return null;
        if (!string.IsNullOrEmpty(box))
        {
            if (ParseBox(box) is not { } b) return null;
            var ring = Wgs84.CreatePolygon([new(b[0], b[1]), new(b[2], b[1]), new(b[2], b[3]), new(b[0], b[3]), new(b[0], b[1])]);
            return new Spot(set, ring, "Selected area", -1);
        }
        var p = await db.HighlightProperties.AsNoTracking().FirstOrDefaultAsync(x => x.SetId == set.Id && x.Name == name);
        return p?.Outline is { IsEmpty: false } ? new Spot(set, p.Outline, p.Name, p.Id) : null;
    }

    public static void Map(WebApplication app)
    {
        var cacheDir = Path.Combine(app.Environment.ContentRootPath, "App_Data", "terrain-cache");

        app.MapGet("/api/3d/scene", async (string? p, string? box, HttpContext h, AppDbContext db) =>
        {
            h.Response.Headers.CacheControl = "private, no-store";
            if (await Find(h, db, p, box) is not { } f) return Results.NotFound();
            var a = AreaOf(f.Outline);
            bool In((double E, double N) q) => q.E >= a.E0 && q.E <= a.E1 && q.N >= a.N0 && q.N <= a.N1;
            var all = await db.HighlightProperties.AsNoTracking().Where(x => x.SetId == f.Set.Id && x.Outline != null).ToListAsync();
            var grounds = all.Where(x => x.Outline is { IsEmpty: false } o && (x.Id == f.Id || o.Coordinates.Any(c => In(Utm(c.Y, c.X, a.Zone)))))
                .Select(x => new { name = x.Name, main = x.Id == f.Id, nbr = x.IsNeighbour, geometry = HighlightSets.GeoJson(x.Outline!) }).ToList();

            // drill holes in the box. A path is drawn only when the record gives all it takes: length, dip 1-90, and a bearing unless vertical.
            // Underground holes start at a depth the record doesn't give, so they get a collar and no path.
            var mid = f.Outline.EnvelopeInternal.Centre;
            double dLat = (a.N1 - a.N0) / 111000 / 2 * 1.1, dLon = (a.E1 - a.E0) / 111000 / Math.Cos(mid.Y * Math.PI / 180) / 2 * 1.1;
            double s = mid.Y - dLat, n = mid.Y + dLat, w = mid.X - dLon, e = mid.X + dLon;
            var rows = await db.DrillHoles.AsNoTracking().Where(x => x.Lat >= s && x.Lat <= n && x.Lon >= w && x.Lon <= e)
                .OrderByDescending(x => x.LengthM).Select(x => new { x.Id, x.Lat, x.Lon, x.LengthM, x.Azimuth, x.Dip, x.HoleType, x.CompanyHoleId, x.Year, x.Company }).ToListAsync();
            var inBox = rows.Where(x => In(Utm(x.Lat, x.Lon, a.Zone))).ToList();
            var holes = inBox.Take(MaxHoles).Select(x =>
            {
                var under = x.HoleType?.StartsWith("Underground", StringComparison.OrdinalIgnoreCase) == true;
                double? dip = x.Dip is { } d && Math.Abs(d) is >= 1 and <= 90 ? Math.Abs(d) : null;
                double? az = x.Azimuth is >= 0 and <= 360 ? x.Azimuth : null;
                var path = !under && x.LengthM is > 0 and < 6000 && dip is not null && (az is not null || dip >= 89.5);
                // 7-9: the hole's own name, year and company for the hover label (2026-12-22); the company part only, never a person (PublicGeo.Firms)
                return new object?[] { x.Id, x.Lat, x.Lon, path ? x.LengthM : null, path ? az ?? 0 : null, path ? dip : null, under ? 1 : 0, x.CompanyHoleId, x.Year, PublicGeo.Firms(x.Company) };
            }).ToList();

            return Results.Json(new
            {
                name = f.Name, zone = a.Zone, e0 = a.E0, n0 = a.N0, cell = a.Cell, cols = a.Cols, rows = a.Rows, photos = PhotoServices.Length,
                box = new[] { w, s, e, n }, holesTotal = inBox.Count, grounds, holes,
                colours = new { accent = HighlightSets.CleanColour(f.Set.ColourAccent) ?? "#d9a441", neighbour = HighlightSets.CleanColour(f.Set.ColourNeighbour) ?? "#3d8bd9" },
            });
        }).RequireAuthorization("DataRoom");

        app.MapGet("/api/3d/ground", async (string? p, string? box, HttpContext h, AppDbContext db) =>
        {
            h.Response.Headers.CacheControl = "private, no-store";
            if (await Find(h, db, p, box) is not { } f) return Results.NotFound();
            var a = AreaOf(f.Outline);
            try { return Results.Bytes(await Cached(cacheDir, $"g2|{a.Key}", ".u16", () => Ground(a)), "application/octet-stream"); }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidDataException)
            {
                app.Logger.LogWarning(ex, "3D ground for {Property} did not load from Ontario", f.Name);
                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            }
        }).RequireAuthorization("DataRoom");

        // has this box's ground been fetched from Ontario yet? For the 3D drag corners' "first time: 1-3 min" note (2026-12-25, Graham). Files only, no Ontario call.
        app.MapGet("/api/3d/ready", (string? box) =>
        {
            if (ParseBox(box) is not { } b) return Results.NotFound();
            var a = AreaOf(Wgs84.CreatePolygon([new(b[0], b[1]), new(b[2], b[1]), new(b[2], b[3]), new(b[0], b[3]), new(b[0], b[1])]));
            var f = Path.Combine(cacheDir, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"g2|{a.Key}")))[..24] + ".u16");   // as Cached()
            return Results.Json(new { ground = File.Exists(f) });
        }).RequireAuthorization("DataRoom");

        app.MapGet("/api/3d/photo/{i:int}", async (int i, string? p, string? box, HttpContext h, AppDbContext db) =>
        {
            h.Response.Headers.CacheControl = "private, no-store";
            if (i < 0 || i >= PhotoServices.Length || await Find(h, db, p, box) is not { } f) return Results.NotFound();
            var a = AreaOf(f.Outline);
            try
            {
                // an empty file in the cache = Ontario answered and has no picture there (asked again after a week)
                var jpg = await Cached(cacheDir, $"p|{PhotoServices[i].Name}|{PhotoServices[i].Finest}|{a.Key}", ".jpg", () => Photo(PhotoServices[i], a));
                return jpg.Length > 0 ? Results.Bytes(jpg, "image/jpeg") : Results.NotFound();
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidDataException)
            {
                app.Logger.LogWarning(ex, "3D photo {I} for {Property} did not load from Ontario", i, f.Name);
                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            }
        }).RequireAuthorization("DataRoom");

        // the best gold down the area's holes, for the 3D Drill holes summary (2026-12-24, Graham: "Add best assays"). Same reading rules as a
        // property pack (PackGold: held reports, checked values, standards, CheckedOnly outside Development); holes in the 3D block only.
        // Best interval per hole, best 10 holes; each with its report and page.
        app.MapGet("/api/3d/gold", async (string? p, string? box, HttpContext h, AppDbContext db, IWebHostEnvironment env, CancellationToken ct) =>
        {
            h.Response.Headers.CacheControl = "private, no-store";
            if (await Find(h, db, p, box) is not { } f) return Results.NotFound();
            var a = AreaOf(f.Outline);
            // kept 30 min per area (2026-12-25): a big area takes 30 s-2 min (PackGold over every hole's reports), and a busy PC times SQL out
            var gk = $"{a.Key}|{PropertyFacts.CheckedOnly}";
            if (GoldCache.TryGetValue(gk, out var gc) && gc.At > DateTime.UtcNow.AddMinutes(-30)) return Results.Json(gc.Body);
            bool In((double E, double N) q) => q.E >= a.E0 && q.E <= a.E1 && q.N >= a.N0 && q.N <= a.N1;
            var mid = f.Outline.EnvelopeInternal.Centre;
            double dLat = (a.N1 - a.N0) / 111000 / 2 * 1.1, dLon = (a.E1 - a.E0) / 111000 / Math.Cos(mid.Y * Math.PI / 180) / 2 * 1.1;
            double s = mid.Y - dLat, n = mid.Y + dLat, w = mid.X - dLon, e = mid.X + dLon;
            var holes = (await db.DrillHoles.AsNoTracking().Where(x => x.Lat >= s && x.Lat <= n && x.Lon >= w && x.Lon <= e).ToListAsync(ct))
                .Where(x => In(Utm(x.Lat, x.Lon, a.Zone))).ToList();
            db.Database.SetCommandTimeout(120);   // a big area's report query passes 30 s when the PC is short of memory (the answer is then kept, above)
            var (gold, note) = await PackGold.ReadAsync(db, env, holes, ct);
            // the same hole under two spellings (2026-12-25, Graham: "Fix the duplicates"): MG04-03 / MG-04-03, MG04-1 / MG-04-01..., one log filed in two
            // reports, plotted ~800 m apart by the province with lengths and directions that do not always agree. One hole = names equal once dashes,
            // spaces and leading zeros go, and either collars within 50 m (D1-22-18 / D1-22-018, two reports with different best results), or collars
            // within 2 km and the same best sample (from within 0.2 m, value within 2%: ppb vs oz/t rounding)
            var kept = new List<(PackGold.GoldHole G, PackGold.Sample B)>();
            bool OneHole(PackGold.GoldHole g, PackGold.Sample b)
            {
                var k = HoleKey(g.Name);
                double M(PackGold.GoldHole o) => double.Hypot((o.Lat - g.Lat) * 111000, (o.Lon - g.Lon) * 111000 * Math.Cos(g.Lat * Math.PI / 180));
                if (kept.Any(o => HoleKey(o.G.Name) == k && (M(o.G) < 50 || (M(o.G) < 2000 && Math.Abs(o.B.From - b.From) < 0.2 && Math.Abs(o.B.Gpt - b.Gpt) <= 0.02 * Math.Max(o.B.Gpt, b.Gpt))))) return false;
                kept.Add((g, b)); return true;
            }
            var best = gold.Where(g => g.Samples.Count > 0)
                .Select(g => new { g, b = g.Samples.OrderByDescending(x => x.Gpt).ThenByDescending(x => x.To - x.From).First() })
                .Where(x => x.b.Gpt >= 0.1).OrderByDescending(x => x.b.Gpt)
                .Where(x => OneHole(x.g, x.b)).Take(10)   // 0.1 g/t+, one line per hole (the province lists some holes twice)
                .Select(x => new { id = x.g.Id, name = x.g.Name, from = x.b.From, to = x.b.To, gpt = x.b.Gpt, report = x.b.Report, page = x.b.Page, @checked = x.b.Checked })
                .ToList();
            object body = new { note, holes = gold.Count(g => g.Samples.Count > 0), samples = gold.Sum(g => g.Samples.Count), checkedOnly = PropertyFacts.CheckedOnly, best };
            GoldCache[gk] = (DateTime.UtcNow, body);
            return Results.Json(body);
        }).RequireAuthorization("DataRoom");

        // one hole's gold, for the 3D hole card (2026-12-25, Graham: "Selected drill hole needs more information"): same reading rules,
        // how many samples were read and its best intervals, each with its report page
        app.MapGet("/api/3d/gold/hole/{id:int}", async (int id, HttpContext h, AppDbContext db, IWebHostEnvironment env, CancellationToken ct) =>
        {
            h.Response.Headers.CacheControl = "private, no-store";
            if (await db.DrillHoles.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) is not { } hole) return Results.NotFound();
            var (gold, note) = await PackGold.ReadAsync(db, env, [hole], ct);
            var ss = gold.SelectMany(g => g.Samples).ToList();
            // "cut" (2026-12-25, Graham): where the report says the company used a lower value in its averages (checked-values.json "cut", "cutPage")
            var cuts = new List<System.Text.Json.Nodes.JsonNode>();
            var cvf = Path.Combine(env.ContentRootPath, "Data", "Seed", "checked-values.json");
            if (File.Exists(cvf) && System.Text.Json.Nodes.JsonNode.Parse(await File.ReadAllTextAsync(cvf, ct)) is System.Text.Json.Nodes.JsonArray arr)
                cuts = arr.Where(c => c?["cut"] is not null).Select(c => c!).ToList();
            System.Text.Json.Nodes.JsonNode? CutOf(PackGold.Sample x) => cuts.FirstOrDefault(c => (string?)c["report"] == x.Report && (int?)c["page"] == x.Page
                && double.TryParse((string?)c["was"], NumberStyles.Float, CultureInfo.InvariantCulture, out var w) && Math.Abs(w - x.Gpt) < 0.01);
            var best = ss.OrderByDescending(x => x.Gpt).ThenByDescending(x => x.To - x.From).Take(5)
                .Select(x => (x, c: CutOf(x)))
                .Select(t => new { from = t.x.From, to = t.x.To, gpt = t.x.Gpt, report = t.x.Report, page = t.x.Page, @checked = t.x.Checked,
                    cut = double.TryParse((string?)t.c?["cut"], NumberStyles.Float, CultureInfo.InvariantCulture, out var cv) ? cv : (double?)null, cutPage = (int?)t.c?["cutPage"] }).ToList();
            return Results.Json(new { note, samples = ss.Count, over1 = ss.Count(x => x.Gpt >= 1), checkedOnly = PropertyFacts.CheckedOnly, best });
        }).RequireAuthorization("DataRoom");
    }

    // a hole name for comparing: upper case, letters and digit groups only, leading zeros off ("MG-04-01" and "MG04-1" -> "MG|4|1")
    static string HoleKey(string name) => string.Join("|", System.Text.RegularExpressions.Regex.Matches(name.ToUpperInvariant(), "[A-Z]+|[0-9]+")
        .Select(m => char.IsDigit(m.Value[0]) ? m.Value.TrimStart('0') is { Length: > 0 } t ? t : "0" : m.Value));

    // ---------- Ontario's image services ----------
    static async Task<byte[]> Ground(Area a)
    {
        var lidar = Heights(Dtm, a); var dem = Heights(Dem, a);
        await Task.WhenAll(lidar, dem);
        float[] l = lidar.Result, d = dem.Result;
        // at some sizes (seen at 10-14 m cells) the LiDAR service leaves out ground it does have, without an error; at 5 m it is complete.
        // So a partly covered box is asked for again on a grid m times finer, and every m-th height fills the holes.
        int m = (int)Math.Ceiling(a.Cell / 5), got = l.Count(Ok);
        if (got > l.Length * 0.005 && got < l.Length * 0.98 && m > 1 && Math.Max(a.Cols, a.Rows) * m <= 6500)
        {
            var fine = new Area(a.Zone, a.E0, a.N0, a.Cell / m, (a.Cols - 1) * m + 1, (a.Rows - 1) * m + 1);
            var g = await Heights(Dtm, fine);
            for (var r = 0; r < a.Rows; r++) for (var c = 0; c < a.Cols; c++)
                if (!Ok(l[r * a.Cols + c])) l[r * a.Cols + c] = g[r * m * fine.Cols + c * m];
        }
        var z = new ushort[a.Cols * a.Rows + 1]; int have = 0, fromLidar = 0;
        for (var i = 0; i < l.Length; i++)
        {
            var v = Ok(l[i]) ? l[i] : Ok(d[i]) ? d[i] : float.NaN;
            if (float.IsNaN(v)) continue;
            have++; if (Ok(l[i])) fromLidar++;
            z[i] = (ushort)Math.Clamp(Math.Round(v * 10), 1, 65535);
        }
        if (have == 0) throw new InvalidDataException("no heights in the box");
        z[^1] = (ushort)Math.Round(100.0 * fromLidar / l.Length);
        var b = new byte[z.Length * 2]; Buffer.BlockCopy(z, 0, b, 0, b.Length); return b;
        static bool Ok(float v) => v is > -100 and < 2000;
    }

    // heights at the grid points, rows from the north: the box grows by half a cell so the service's cell centres land on the points
    static async Task<float[]> Heights(string svc, Area a)
    {
        var b = await Get(svc, a, a.Cell / 2, a.Cols, a.Rows, "&format=bip&pixelType=F32&noData=-9999&interpolation=RSP_BilinearInterpolation");
        var z = new float[a.Cols * a.Rows];
        if (b.Length < z.Length * 4) throw new InvalidDataException($"{svc}: {b.Length} bytes, {z.Length * 4} expected");   // (an error page, not heights)
        Buffer.BlockCopy(b, 0, z, 0, z.Length * 4);
        return z;
    }

    static async Task<byte[]> Photo((string Name, double Finest) svc, Area a)
    {
        double w = a.E1 - a.E0, h = a.N1 - a.N0, res = Math.Max(svc.Finest, Math.Max(w, h) / 3200);
        int pw = (int)(w / res), ph = (int)(h / res);
        var b = await Get(svc.Name, a, 0, pw, ph, "&format=jpg&compressionQuality=80");
        if (b.Length < 4 || b[0] != 0xFF || b[1] != 0xD8) throw new InvalidDataException($"{svc.Name}: not a photo");
        return b.Length < (long)pw * ph / 50 ? [] : b;   // all black = not flown here (an all-black JPEG is about 1 byte per 58 pixels)
    }

    static async Task<byte[]> Get(string svc, Area a, double grow, int w, int h, string more)
    {
        static string N(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
        var url = $"{Base}{svc}/ImageServer/exportImage?bbox={N(a.E0 - grow)},{N(a.N0 - grow)},{N(a.E1 + grow)},{N(a.N1 + grow)}&bboxSR={a.Epsg}&imageSR={a.Epsg}&size={w},{h}&f=image{more}";
        try { return await Http.GetByteArrayAsync(url); }
        catch (HttpRequestException) { await Task.Delay(2000); return await Http.GetByteArrayAsync(url); }
    }

    static async Task<byte[]> Cached(string dir, string key, string ext, Func<Task<byte[]>> make)
    {
        var f = Path.Combine(dir, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..24] + ext);
        bool Have() => new FileInfo(f) is { Exists: true } i && (i.Length > 0 || i.LastWriteTimeUtc > DateTime.UtcNow.AddDays(-7));
        if (Have()) return await File.ReadAllBytesAsync(f);
        var gate = Gates.GetOrAdd(f, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync();
        try
        {
            if (Have()) return await File.ReadAllBytesAsync(f);
            var b = await make();
            Directory.CreateDirectory(dir);
            await File.WriteAllBytesAsync(f + ".part", b); File.Move(f + ".part", f, true);
            return b;
        }
        finally { gate.Release(); }
    }
}
