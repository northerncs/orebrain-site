using System.Globalization;
using System.IO.Compression;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;
using OreBrain.Data;

namespace OreBrain.Services;

/// <summary>Survey readings and merges (import plan stage C, 2026-12-23; Graham: "a 2021 survey and a 2022 survey ... merge them into one or keep them separate or hybrid").
/// <list type="bullet">
/// <item><b>Readings</b> (upload kind "readings"): a CSV (or a .zip holding one) of points with a value - magnetics, a soil element, any number read along lines.
///   Gridded here into a survey picture (inverse-distance within a radius worked out from the line spacing, on a longitude / latitude raster so it sits true
///   on /map and in 3D), coloured by histogram equalisation. Stored as a dataset of kind "picture", so it draws like any picture; the original CSV is kept for merges.</item>
/// <item><b>Merge</b>: two or more readings datasets of one unit gridded together. Surveys flown in different years read at different base levels, so each is first
///   shifted by the median difference to the first one over the 25 m cells both cover; the shift and the method are written on the merged layer.
///   The merge is a dataset of its own beside the originals, so a client can show each survey, the merge, or both. Its audience is the strictest of its sources.</item>
/// </list></summary>
public static partial class SetData
{
    public readonly record struct Reading(double E, double N, double V);
    public sealed record Readings(List<Reading> Rows, int Zone, string Column, string? Unit);
    const int MaxReadings = 2_000_000;

    static readonly string[] XCols = ["easting", "east", "utm_e", "utme", "x", "e"], YCols = ["northing", "north", "utm_n", "utmn", "y", "n"];
    static readonly string[] LonCols = ["lon", "long", "longitude"], LatCols = ["lat", "latitude"];
    static readonly string[] ValueCols = ["value", "total_field_nt", "total_field", "tmi", "levelled_tmi", "corrected_nt", "mag", "nt", "reading"];
    static readonly HashSet<string> NotValue = ["easting", "east", "utm_e", "utme", "x", "e", "northing", "north", "utm_n", "utmn", "y", "n", "lon", "long", "longitude", "lat", "latitude",
        "zone", "utm_zone", "line", "line_label", "station", "id", "reading_id", "fid", "alt", "alt_m", "altitude", "elev", "elevation", "z", "time", "date", "year", "survey_year"];

    /// <summary>Reads a readings CSV: x/easting + y/northing (UTM NAD83, zone from a zone column or the form) or lon/lat, and the value column
    /// (one named value / total_field_nt / tmi ..., else the last numeric one that isn't a coordinate, line or height).</summary>
    public static Readings ReadReadings(string path, string fileName, int zone)
    {
        TextReader rd; ZipArchive? zip = null;
        if (Path.GetExtension(fileName).Equals(".zip", StringComparison.OrdinalIgnoreCase))
        {
            zip = ZipFile.OpenRead(path);
            var e = zip.Entries.FirstOrDefault(x => IsCsv(x.Name)) ?? throw new InvalidDataException("No .csv in the zip.");
            rd = new StreamReader(e.Open());
        }
        else rd = new StreamReader(path);
        Table t;
        using (rd) t = ReadTable(rd);
        zip?.Dispose();
        if (t.Rows.Count == 0) throw new InvalidDataException("The CSV has no rows.");
        if (t.Rows.Count > MaxReadings) throw new InvalidDataException($"Over {MaxReadings:N0} readings: split the survey into parts.");
        int xi = t.Col(XCols), yi = t.Col(YCols); bool ll = false;
        if (xi < 0 || yi < 0) { xi = t.Col(LonCols); yi = t.Col(LatCols); ll = true; }
        if (xi < 0 || yi < 0) throw new InvalidDataException("The CSV needs easting / northing (or x / y) or longitude / latitude columns.");
        var vi = t.Col(ValueCols);
        if (vi < 0)
            for (int i = t.Head.Count - 1; i >= 0; i--)
                if (!NotValue.Contains(t.Head[i]) && t.Rows.Take(50).Count(r => t.D(r, i) is not null) >= Math.Min(25, t.Rows.Count)) { vi = i; break; }
        if (vi < 0) throw new InvalidDataException("No value column: name it \"value\" (or total_field_nt, tmi ...).");
        var zi = t.Col("zone", "utm_zone");
        var rows = new List<Reading>(t.Rows.Count);
        var fileZone = zi >= 0 ? t.Rows.Select(r => t.D(r, zi)).FirstOrDefault(v => v is >= 14 and <= 18) : null;
        var raw = t.Rows.Select(r => (X: t.D(r, xi), Y: t.D(r, yi), V: t.D(r, vi))).Where(r => r.X is not null && r.Y is not null && r.V is not null).ToList();
        if (raw.Count < 20) throw new InvalidDataException("Fewer than 20 rows with a position and a value.");
        if (!ll && raw.All(r => Math.Abs(r.X!.Value) <= 180 && Math.Abs(r.Y!.Value) <= 90)) ll = true;   // x/y given in degrees
        if (ll)
        {
            if (raw.Any(r => r.X > 0)) throw new InvalidDataException("Longitudes must be negative (west) for Ontario: are latitude and longitude swapped?");
            var z = Utm.ZoneOf(raw.Average(r => r.X!.Value));
            foreach (var r in raw) { var (e, n) = Terrain.Utm(r.Y!.Value, r.X!.Value, z); rows.Add(new(e, n, r.V!.Value)); }
            return new(rows, z, t.Head[vi], UnitOf(t.Head[vi]));
        }
        if (raw.Any(r => r.X is < 160_000 or > 840_000 || r.Y is < 4_600_000 or > 6_300_000))
            throw new InvalidDataException("Eastings / northings don't look like UTM in Ontario (local grid or NAD27 offsets aren't read: convert to UTM NAD83 first).");
        foreach (var r in raw) rows.Add(new(r.X!.Value, r.Y!.Value, r.V!.Value));
        return new(rows, (int?)fileZone ?? zone, t.Head[vi], UnitOf(t.Head[vi]));
    }
    static string? UnitOf(string col) => col.EndsWith("_nt") || col is "nt" or "tmi" or "levelled_tmi" or "mag" or "total_field" ? "nT"
        : col.EndsWith("_ppm") ? "ppm" : col.EndsWith("_ppb") ? "ppb" : col.EndsWith("_pct") ? "%" : null;

    /// <summary>A readings file as a survey picture (for SaveAsync).</summary>
    static Read ReadReadingsPicture(string path, string fileName, int zone)
    {
        var r = ReadReadings(path, fileName, zone);
        var (png, shape, props) = Grid(r.Rows, r.Zone, r.Unit, $"{r.Rows.Count:N0} readings ({r.Column})");
        props["readings"] = true; props["zone"] = r.Zone; props["column"] = r.Column;
        return new Read([(shape, Path.GetFileNameWithoutExtension(fileName), props.ToJsonString())],
            $"readings, {r.Rows.Count:N0} rows, value column \"{r.Column}\", UTM zone {r.Zone}; gridded: {props["method"]}", (png, ".png"));
    }

    // ---- gridding
    static readonly (double At, int R, int G, int B)[] Ramp = [(0, 26, 42, 156), (.17, 31, 120, 209), (.33, 34, 195, 195), (.5, 60, 194, 60), (.67, 242, 226, 58), (.83, 240, 138, 36), (1, 232, 48, 90)];
    static (int R, int G, int B) RampAt(double p)
    {
        for (int i = 1; i < Ramp.Length; i++)
            if (p <= Ramp[i].At)
            {
                var a = Ramp[i - 1]; var b = Ramp[i]; var f = (p - a.At) / (b.At - a.At);
                return ((int)(a.R + (b.R - a.R) * f), (int)(a.G + (b.G - a.G) * f), (int)(a.B + (b.B - a.B) * f));
            }
        return (Ramp[^1].R, Ramp[^1].G, Ramp[^1].B);
    }

    /// <summary>Grids readings (UTM metres) onto a longitude / latitude raster: inverse distance squared over every reading within the radius,
    /// blank where none. Radius = 3 x the typical distance (75th percentile) from a spot inside the survey to its nearest reading (15-120 m), so it bridges the lines and no more.</summary>
    internal static (byte[] Png, Geometry Bounds, JsonObject Props) Grid(List<Reading> rows, int zone, string? unit, string what, string? extraMethod = null, double smooth = 0, double maxRad = 120)
    {
        double e0 = rows.Min(r => r.E), e1 = rows.Max(r => r.E), n0 = rows.Min(r => r.N), n1 = rows.Max(r => r.N);
        // buckets of 25 m for the spacing check, then of the radius for gridding
        static long Key(int i, int j) => ((long)i << 32) ^ (uint)j;
        Dictionary<long, List<int>> Buckets(double size)
        {
            var b = new Dictionary<long, List<int>>();
            for (int k = 0; k < rows.Count; k++) { var key = Key((int)Math.Floor(rows[k].E / size), (int)Math.Floor(rows[k].N / size)); if (!b.TryGetValue(key, out var l)) b[key] = l = []; l.Add(k); }
            return b;
        }
        var b25 = Buckets(25); var rnd = new Random(7); var nn = new List<double>(); var reach2 = Math.Pow(Math.Max(150, maxRad * 1.25), 2);
        for (int s = 0; s < 3000; s++)
        {
            double x = e0 + rnd.NextDouble() * (e1 - e0), y = n0 + rnd.NextDouble() * (n1 - n0), best = double.MaxValue;
            int ci = (int)Math.Floor(x / 25), cj = (int)Math.Floor(y / 25), quad = 0;
            int reachCells = (int)Math.Ceiling(Math.Max(150, maxRad * 1.25) / 25);
            for (int i = ci - reachCells; i <= ci + reachCells; i++) for (int j = cj - reachCells; j <= cj + reachCells; j++)
                    if (b25.TryGetValue(Key(i, j), out var l))
                        foreach (var k in l)
                        {
                            double dx = rows[k].E - x, dy = rows[k].N - y, d = dx * dx + dy * dy;
                            if (d < best) best = d;
                            if (d < reach2) quad |= (dx >= 0 ? 1 : 2) * (dy >= 0 ? 1 : 4);
                        }
            // only spots inside the survey (readings in all four quarters round them): a survey in patches has wide empty ground in its box
            if (quad == (1 | 2 | 4 | 8)) nn.Add(Math.Sqrt(best));
        }
        nn.Sort();
        var p75 = nn.Count > 0 ? nn[(int)(nn.Count * .75)] : 20;
        var rad = Math.Clamp(3 * p75, 15, maxRad);   // 12.5 m lines: ~19 m; 25 m lines: ~30 m; 100 m lines: ~110 m
        e0 -= rad / 2; e1 += rad / 2; n0 -= rad / 2; n1 += rad / 2;
        var cell = Math.Max(2.5, Math.Max(e1 - e0, n1 - n0) / 1500);
        // the raster in longitude / latitude: the box round the four UTM corners
        var corners = new[] { Utm.To(e0, n0, zone), Utm.To(e1, n0, zone), Utm.To(e0, n1, zone), Utm.To(e1, n1, zone) };
        double w = corners.Min(c => c.Lon), ea = corners.Max(c => c.Lon), so = corners.Min(c => c.Lat), no = corners.Max(c => c.Lat);
        var midLat = (so + no) / 2;
        int nx = (int)Math.Ceiling((ea - w) * 111_320 * Math.Cos(midLat * Math.PI / 180) / cell), ny = (int)Math.Ceiling((no - so) * 110_950 / cell);
        nx = Math.Clamp(nx, 2, 3000); ny = Math.Clamp(ny, 2, 3000);
        var bR = Buckets(rad); var r2 = rad * rad;
        var val = new float[nx * ny];
        Parallel.For(0, ny, py =>
        {
            var lat = no - (py + .5) * (no - so) / ny;
            for (int px = 0; px < nx; px++)
            {
                var lon = w + (px + .5) * (ea - w) / nx;
                var (x, y) = Terrain.Utm(lat, lon, zone);
                int ci = (int)Math.Floor(x / rad), cj = (int)Math.Floor(y / rad);
                double sw = 0, sv = 0;
                for (int i = ci - 1; i <= ci + 1; i++) for (int j = cj - 1; j <= cj + 1; j++)
                        if (bR.TryGetValue(Key(i, j), out var l))
                            foreach (var k in l)
                            {
                                var d = (rows[k].E - x) * (rows[k].E - x) + (rows[k].N - y) * (rows[k].N - y);
                                if (d > r2) continue;
                                var wt = 1 / Math.Max(d, 0.25); sw += wt; sv += wt * rows[k].V;
                            }
                val[py * nx + px] = sw > 0 ? (float)(sv / sw) : float.NaN;
            }
        });
        // optional light smoothing (Ontario survey pictures read off reports: values posted at single stations otherwise show as dots): a Gaussian of
        // smooth x the radius, over gridded cells only (blanks stay blank). 0 = none, as a set's own readings always were.
        if (smooth > 0)
        {
            var sig = smooth * rad / cell; int k = (int)Math.Ceiling(2.5 * sig);
            if (k >= 1)
            {
                var wts = Enumerable.Range(-k, 2 * k + 1).Select(i => Math.Exp(-i * i / (2 * sig * sig))).ToArray();
                float[] Pass(float[] src, bool horiz)
                {
                    var dst = new float[src.Length];
                    Parallel.For(0, ny, py =>
                    {
                        for (int px = 0; px < nx; px++)
                        {
                            var c = src[py * nx + px]; if (float.IsNaN(c)) { dst[py * nx + px] = float.NaN; continue; }
                            double sw = 0, sv = 0;
                            for (int i = -k; i <= k; i++)
                            {
                                int x = horiz ? px + i : px, y = horiz ? py : py + i;
                                if (x < 0 || y < 0 || x >= nx || y >= ny) continue;
                                var v = src[y * nx + x]; if (float.IsNaN(v)) continue;
                                sw += wts[i + k]; sv += wts[i + k] * v;
                            }
                            dst[py * nx + px] = (float)(sv / sw);
                        }
                    });
                    return dst;
                }
                val = Pass(Pass(val, true), false);
            }
        }
        // colours by histogram equalisation (rank among the gridded cells), as kirklandgold.com's magnetics
        var sorted = val.Where(v => !float.IsNaN(v)).ToArray(); Array.Sort(sorted);
        if (sorted.Length == 0) throw new InvalidDataException("Nothing could be gridded.");
        double Q(double p) => sorted[(int)Math.Clamp(p * (sorted.Length - 1), 0, sorted.Length - 1)];
        var px4 = new byte[nx * ny * 4];
        for (int i = 0; i < val.Length; i++)
        {
            if (float.IsNaN(val[i])) continue;
            var rank = Array.BinarySearch(sorted, val[i]); if (rank < 0) rank = ~rank;
            var (cr, cg, cb) = RampAt((double)rank / Math.Max(1, sorted.Length - 1));
            px4[i * 4] = (byte)cr; px4[i * 4 + 1] = (byte)cg; px4[i * 4 + 2] = (byte)cb; px4[i * 4 + 3] = 255;
        }
        var legend = new JsonArray();
        foreach (var p in new[] { 0, .05, .25, .5, .75, .95, 1 }) { var (cr, cg, cb) = RampAt(p); legend.Add(new JsonObject { ["p"] = p, ["value"] = Math.Round(Q(p), 2), ["colour"] = $"#{cr:x2}{cg:x2}{cb:x2}" }); }
        var method = $"inverse distance within {rad:0} m on a {cell:0.#} m grid" + (smooth > 0 ? $", smoothed over ~{smooth * rad:0} m" : "") + $", colours by rank (histogram-equalised); {what}" + (extraMethod is null ? "" : "; " + extraMethod);
        var props = new JsonObject
        {
            ["image"] = "grid.png", ["unit"] = unit, ["method"] = method, ["coords"] = $"UTM NAD83 zone {zone}",
            ["scale"] = new JsonObject { ["kind"] = "histogram-equalized", ["p5"] = Math.Round(Q(.05), 2), ["p50"] = Math.Round(Q(.5), 2), ["p95"] = Math.Round(Q(.95), 2), ["unit"] = unit },
            ["legend"] = legend, ["count"] = rows.Count,
        };
        var shape = Gf.CreatePolygon([new(w, so), new(ea, so), new(ea, no), new(w, no), new(w, so)]);
        return (EncodePngRgba(nx, ny, px4), shape, props);
    }

    static byte[] EncodePngRgba(int w, int h, byte[] rgba)
    {
        using var ms = new MemoryStream();
        ms.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        void Chunk(string type, byte[] data)
        {
            var len = BitConverter.GetBytes(data.Length); Array.Reverse(len); ms.Write(len);
            var td = System.Text.Encoding.ASCII.GetBytes(type).Concat(data).ToArray(); ms.Write(td);
            var crc = BitConverter.GetBytes(Crc32(td)); Array.Reverse(crc); ms.Write(crc);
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
    static readonly uint[] Crc32Table = Enumerable.Range(0, 256).Select(n => { uint c = (uint)n; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1; return c; }).ToArray();
    static uint Crc32(byte[] d) { uint c = 0xFFFFFFFF; foreach (var x in d) c = Crc32Table[(c ^ x) & 0xFF] ^ (c >> 8); return c ^ 0xFFFFFFFF; }

    // ---- merging
    /// <summary>The set's readings datasets (gridded pictures whose original CSV is kept), for the merge form.</summary>
    public static async Task<List<SetDataset>> MergeableAsync(AppDbContext db, int setId) =>
        (await db.SetDatasets.AsNoTracking().Include(d => d.Features).Where(d => d.SetId == setId && d.Kind == "picture" && d.FileName != null).ToListAsync())
        .Where(d => d.Features.Any(f => f.Props != null && f.Props.Contains("\"readings\":true"))).ToList();

    /// <summary>Grids two or more readings datasets together, each first levelled to the first (median difference over shared 25 m cells).</summary>
    public static async Task<SetDataset> MergeAsync(AppDbContext db, IWebHostEnvironment env, int setId, IReadOnlyList<int> ids, string? name, string? label, string? by, CancellationToken ct)
    {
        if (ids.Distinct().Count() < 2) throw new InvalidDataException("Pick two or more surveys to merge.");
        var all = await MergeableAsync(db, setId);
        var picked = ids.Distinct().Select(id => all.FirstOrDefault(d => d.Id == id) ?? throw new InvalidDataException("A picked survey isn't a readings survey of this set.")).ToList();
        var sets = new List<(SetDataset D, List<Reading> R, string? Unit)>();
        int zone = 0;
        foreach (var d in picked)
        {
            var p = JsonNode.Parse(d.Features[0].Props!)!;
            var z = (int?)p["zone"] ?? 17;
            var path = Path.Combine(Folder(env, setId), d.FileName!);
            if (!File.Exists(path)) throw new InvalidDataException($"The original file of \"{Title(d)}\" is missing: upload it again.");
            var r = ReadReadings(path, d.FileName!, z);
            if (zone == 0) zone = r.Zone;
            var rows = r.Zone == zone ? r.Rows : r.Rows.Select(x => { var (la, lo) = Utm.To(x.E, x.N, r.Zone); var (e, n) = Terrain.Utm(la, lo, zone); return new Reading(e, n, x.V); }).ToList();
            sets.Add((d, rows, (string?)p["unit"]));
        }
        if (sets.Select(s => s.Unit ?? "").Distinct().Count() > 1) throw new InvalidDataException("The picked surveys are in different units: merge only one kind of reading.");
        // level each to the first over the 25 m cells both cover
        static Dictionary<long, double> Cells(List<Reading> r) => r.GroupBy(x => ((long)Math.Floor(x.E / 25) << 32) ^ (uint)Math.Floor(x.N / 25)).ToDictionary(g => g.Key, g => g.Average(x => x.V));
        var refCells = Cells(sets[0].R); var notes = new List<string>(); var merged = new List<Reading>(sets[0].R);
        foreach (var s in sets.Skip(1))
        {
            var c = Cells(s.R);
            var diffs = c.Where(kv => refCells.ContainsKey(kv.Key)).Select(kv => refCells[kv.Key] - kv.Value).OrderBy(x => x).ToList();
            double shift = 0;
            if (diffs.Count >= 20) { shift = diffs[diffs.Count / 2]; notes.Add($"{Title(s.D)} shifted {shift:+0.#;-0.#;0} {s.Unit} to {Title(sets[0].D)} (median over {diffs.Count:N0} shared 25 m cells)"); }
            else notes.Add($"{Title(s.D)} not levelled: under 20 shared 25 m cells with {Title(sets[0].D)}");
            merged.AddRange(s.R.Select(x => x with { V = x.V + shift }));
        }
        var (png, shape, props) = Grid(merged, zone, sets[0].Unit, $"{merged.Count:N0} readings from {sets.Count} surveys", string.Join("; ", notes));
        props["readings"] = false; props["merge"] = true; props["zone"] = zone; props["mergeOf"] = new JsonArray(picked.Select(d => (JsonNode)d.Id).ToArray());
        var d0 = picked[0];
        var ds = new SetDataset
        {
            SetId = setId, Kind = "picture",
            Name = string.IsNullOrWhiteSpace(name) ? d0.Name + " (merged)" : name.Trim(),
            Label = string.IsNullOrWhiteSpace(label) ? string.Join(" + ", picked.Select(d => d.Label ?? d.Name)) : label.Trim(),
            Audience = picked.Any(d => d.Audience != "set") ? "admin" : "set",   // the strictest of its sources
            Colour = d0.Colour, Source = Trunc("Merged on Ore Brain from " + string.Join(" and ", picked.Select(Title)) + ". " + string.Join(" | ", picked.Select(d => d.Source).OfType<string>().Distinct()), 400),
            ReadNote = Trunc("merge: " + props["method"], 400), Count = 1, W = shape.EnvelopeInternal.MinX, S = shape.EnvelopeInternal.MinY, E = shape.EnvelopeInternal.MaxX, N = shape.EnvelopeInternal.MaxY,
            CreatedBy = by,
        };
        ds.Features = [new SetFeature { Shape = shape, Name = ds.Name, Props = props.ToJsonString() }];
        db.SetDatasets.Add(ds);
        await db.SaveChangesAsync(ct);
        var dir = Folder(env, setId); Directory.CreateDirectory(dir);
        await File.WriteAllBytesAsync(Path.Combine(dir, $"{ds.Id}-image.png"), png, ct);
        return ds;
    }
    static string Title(SetDataset d) => d.Label is null ? d.Name : $"{d.Name} {d.Label}";
}
