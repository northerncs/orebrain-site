using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;
using OreBrain.Data;

namespace OreBrain.Services;

/// <summary>Import plan stage F (2026-12-23): for each upload kind, the columns it reads (shown on Admin › Own map data), a made-up sample file to download,
/// and a check that reads a file without saving it and says what would go in and what looks wrong. The column names here must match the readers
/// (SetData.cs CsvRead, SetDataReaders.cs ReadHoles, SetDataGrid.cs ReadReadings, SetDataModels.cs ReadModel): change both.</summary>
public static partial class SetData
{
    public sealed record GuideCol(string Name, string Also, bool Need, string Means);
    public sealed record Guide(string Files, GuideCol[] Cols, string? Tip);

    static readonly GuideCol[] XY =
    [
        new("x", "easting, east, e, lon, long, longitude", true, "UTM easting (NAD83) or longitude (negative in Ontario)"),
        new("y", "northing, north, n, lat, latitude", true, "UTM northing or latitude"),
    ];
    const string ShapeFiles = "GeoJSON, KML / KMZ, a zipped shapefile (.zip with .shp, .dbf, .prj), ASCII DXF, or a CSV of points. UTM NAD83 or longitude / latitude; NAD27 and local grids are refused.";
    static Guide Shapes(string? tip) => new(ShapeFiles,
        [.. XY, new("line", "line_name, linename, line_id", false, "CSV only: points with the same line value are joined, in file order, into one line"),
            new("name", "label, line, id, text, title, station (shapefile / GeoJSON attributes too)", false, "shown as the shape's name")], tip);
    static Guide Points(string? tip) => new("A CSV (or GeoJSON / KML / shapefile of points).",
        [.. XY, new("name", "label, id, station", false, "the point's name"),
            new("any other column", "au_ppb, au_gpt, cu_pct, type, year, description ...", false, "kept with the point and shown on its card; samples are coloured by their gold column")], tip);

    public static readonly Dictionary<string, Guide> Guides = new()
    {
        ["gridlines"] = Shapes("Name each line as the field grid does (1600E, 200N, Baseline): names become chainage labels (16+00E), and stations are marked every 100 m from a line named Baseline."),
        ["survey"] = Shapes("Survey lines, conductor axes, anomaly outlines. For readings to be gridded into a picture use the kind Survey readings."),
        ["geology"] = Shapes("Outcrops, contacts, veins, faults. A column such as unit or rock is kept and shown."),
        ["land"] = Shapes("Claim blocks, option boundaries. The province's claims are already on the map; this is for the client's own outlines."),
        ["access"] = Shapes("Trails, roads, drill pads, camps."),
        ["shapes"] = Shapes(null),
        ["points"] = Points(null),
        ["samples"] = Points("Give the result with its unit in the column name (au_ppb, au_gpt) so it reads unambiguously. Lab standards and blanks: leave them out."),
        ["showings"] = Points(null),
        ["targets"] = Points("Targets can also be outlines (GeoJSON / shapefile)."),
        ["planned"] = new("A .zip of a collars CSV (as for drill holes, without surveys or assays), or a CSV of points.", [.. XY,
            new("hole", "hole_id, holeid, hole_name, bhid, dhid, name, id", true, "the planned hole's name"),
            new("azimuth / dip / length", "az, azi, bearing / inclination, incl / length_m, depth, eoh", false, "draw the planned path in 3D (dip negative = down)")], null),
        ["holes"] = new("A .zip of CSVs. Each file is found by a word in its name: collar (needed), survey, assay, interval (or lith, log).",
        [
            new("collars: hole", "hole_id, holeid, hole_name, bhid, dhid, name, id", true, "the hole's id; the same id joins the other files"),
            new("collars: x, y", "easting / northing, collar_e / collar_n, lon / lat", true, "collar position, UTM NAD83 or longitude / latitude"),
            new("collars: elev", "z, elevation, rl, collar_elev", false, "collar height above sea level (else the ground's height)"),
            new("collars: length, azimuth, dip", "length_m, depth, eoh / az, azi, bearing / inclination", false, "a straight path when there is no survey (dip negative = down)"),
            new("collars: year, company", "year_drilled, date / operator, drilled_by", false, "shown on the hole (a person's name is never shown)"),
            new("surveys: hole, depth, azimuth, dip", "depth_m, at, distance, from", false, "downhole surveys; the path is worked out by minimum curvature"),
            new("assays: hole, from, to", "from_m, depth_from / to_m, depth_to", false, "the sample's interval along the hole (metres)"),
            new("assays: element, value, unit", "analyte / result / units — or one column per element: au_gpt, au_ppb, cu_pct", false, "the result"),
            new("assays: sample", "sample_id, sample_no", false, "the lab's sample number"),
            new("intervals: hole, from, to, code, description", "lith, rock, unit, type / desc, comment, note", false, "the geologist's log"),
        ], "Depths in metres. Feet must be turned into metres first."),
        ["readings"] = new("A CSV, or a .zip holding one. Up to 2 million readings; gridded into a coloured picture here and kept so it can be merged with another year.",
        [
            new("easting, northing", "x, y, e, n (or lon / lat, longitude / latitude)", true, "where each reading was taken, UTM NAD83 or longitude / latitude"),
            new("value", "total_field_nt, total_field, tmi, levelled_tmi, corrected_nt, mag, nt, reading", false, "the reading; without one of these names the last number column that isn't a position, line or height is used"),
            new("zone", "utm_zone", false, "UTM zone, when it differs from the form's"),
        ], "One survey per file. Load 2021 and 2022 separately with labels, then merge them below if wanted."),
        ["picture"] = new("A .zip with one image (.png, .jpg, .webp; north up, on a longitude / latitude grid) and a .json giving its corners.",
        [
            new("bounds", "bounds_ll = [[south, west], [north, east]]", true, "in the .json: [west, south, east, north] in longitude / latitude"),
            new("title, unit, legend", "", false, "optional in the .json: shown with the picture"),
        ], "A picture in UTM has to be warped to longitude / latitude first (any GIS: export as EPSG:4326)."),
        ["photos"] = new("A .zip of pictures (.jpg, .png ...) and one CSV saying where each was taken. Up to 1,500 photos and 60 MB an upload; add more to the same dataset later.",
        [
            new("file", "filename, photo, image, picture", true, "the picture's file name in the zip"),
            new("x, y", "easting, northing (or lon / lat, longitude / latitude)", true, "where it was taken, UTM NAD83 or longitude / latitude; a core photo goes at its hole's collar"),
            new("caption", "name, title, description, label", false, "shown under the photo"),
            new("taken", "date", false, "when it was taken"),
            new("hole, from, to", "hole_id; from_m, to_m", false, "for core photos: the hole and the metres the boxes cover"),
        ], "Pictures are made smaller here (1,600 px) and their GPS and camera tags are dropped. Other columns are kept and shown with the photo."),
        ["model"] = new("A .zip of .obj shells (vertices in UTM easting, northing, elevation above sea level; one shell per file), and/or depth-slice pictures.",
        [
            new("index.json shells", "[{\"file\", \"name\", \"colour\", \"group\", \"level\"}]", false, "names, colours and groups for the .obj files (the level picker works per group)"),
            new("index.json slices", "[{\"image\", \"bounds\": [w, s, e, n], \"elev\", \"group\", \"name\"}]", false, "flat pictures at an elevation (m above sea level), e.g. an IP model's slices"),
            new("index.json zone", "", false, "UTM zone of the .obj files, when it differs from the form's"),
        ], "At most 200 shells and 2 million corners in one model."),
    };

    // ---- sample files: made up, placed at the set's own ground so a test load lands where it can be seen; every name says EXAMPLE

    public static (byte[] Bytes, string FileName, string Type) Sample(string kind, double lat, double lon)
    {
        var (ei, ni, zone) = Utm.From(lat, lon);
        double e0 = Math.Round(ei / 100.0) * 100, n0 = Math.Round(ni / 100.0) * 100;
        string F(double v) => v.ToString("0.#", CultureInfo.InvariantCulture);
        static byte[] Utf8(string s) => Encoding.UTF8.GetBytes(s.Replace("\r\n", "\n"));
        byte[] Zip(params (string Name, byte[] Data)[] files)
        {
            using var ms = new MemoryStream();
            using (var z = new ZipArchive(ms, ZipArchiveMode.Create, true))
                foreach (var (n, d) in files) { using var s = z.CreateEntry(n).Open(); s.Write(d); }
            return ms.ToArray();
        }
        var sb = new StringBuilder();
        switch (kind)
        {
            case "gridlines" or "survey" or "geology" or "land" or "access" or "shapes":
            {
                // a small grid: a baseline east-west and lines every 100 m north-south, as a GeoJSON in UTM (zone named in crs)
                var feats = new JsonArray();
                JsonObject Line(string name, params (double E, double N)[] pts) => new()
                {
                    ["type"] = "Feature", ["properties"] = new JsonObject { ["name"] = name, ["note"] = "EXAMPLE, made up" },
                    ["geometry"] = new JsonObject { ["type"] = "LineString", ["coordinates"] = new JsonArray(pts.Select(p => (JsonNode)new JsonArray(p.E, p.N)).ToArray()) },
                };
                if (kind == "gridlines")
                {
                    feats.Add(Line("Baseline", (e0 - 300, n0), (e0 + 300, n0)));
                    for (int i = -3; i <= 3; i++) feats.Add(Line($"{1000 + i * 100}E", (e0 + i * 100, n0 - 300), (e0 + i * 100, n0 + 300)));
                }
                else
                {
                    feats.Add(Line($"EXAMPLE {kind} line A", (e0 - 250, n0 - 150), (e0, n0 + 50), (e0 + 250, n0 + 200)));
                    feats.Add(Line($"EXAMPLE {kind} line B", (e0 - 200, n0 + 250), (e0 + 200, n0 - 250)));
                }
                var fc = new JsonObject { ["type"] = "FeatureCollection", ["crs"] = new JsonObject { ["type"] = "name", ["properties"] = new JsonObject { ["name"] = $"urn:ogc:def:crs:EPSG::{26900 + zone}" } }, ["features"] = feats };
                return (Utf8(fc.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true })), $"example-{kind}.geojson", "application/geo+json");
            }
            case "samples" or "showings" or "targets" or "points":
            {
                var rnd = new Random(7);
                sb.AppendLine(kind == "samples" ? "easting,northing,sample,type,au_ppb,cu_ppm,year" : "easting,northing,name,description");
                for (int i = 1; i <= (kind == "samples" ? 25 : 5); i++)
                {
                    double e = e0 + rnd.Next(-400, 400), n = n0 + rnd.Next(-400, 400);
                    sb.AppendLine(kind == "samples" ? $"{F(e)},{F(n)},EX{1000 + i},{(i % 3 == 0 ? "channel" : "grab")},{F(Math.Round(Math.Exp(rnd.NextDouble() * 8)))},{rnd.Next(5, 900)},2024"
                                                    : $"{F(e)},{F(n)},EXAMPLE {kind[..^1]} {i},made up for the column guide");
                }
                return (Utf8(sb.ToString()), $"example-{kind}.csv", "text/csv");
            }
            case "readings":
            {
                // lines 25 m apart, a reading every 5 m: a background with a bump and a gentle slope
                sb.AppendLine("line,easting,northing,total_field_nt");
                for (int l = 0; l <= 16; l++) for (int s = 0; s <= 80; s++)
                {
                    double e = e0 - 200 + l * 25, n = n0 - 200 + s * 5, dx = e - e0 - 40, dy = n - n0 + 30;
                    var v = 56500 + 0.05 * (n - n0) + 450 * Math.Exp(-(dx * dx + dy * dy) / (2 * 70.0 * 70)) + 30 * Math.Sin(e / 37 + n / 53);
                    sb.AppendLine($"L{l * 25}E,{F(e)},{F(n)},{v.ToString("0.0", CultureInfo.InvariantCulture)}");
                }
                return (Utf8(sb.ToString()), "example-readings.csv", "text/csv");
            }
            case "holes" or "planned":
            {
                string col = "hole,x,y,elev,length,azimuth,dip,year,company\n" +
                    $"EX-24-001,{F(e0 - 100)},{F(n0 - 80)},330,250,0,-55,2024,Example Mines Ltd\n" +
                    $"EX-24-002,{F(e0 + 60)},{F(n0 - 120)},332,300,350,-60,2024,Example Mines Ltd\n";
                if (kind == "planned") return (Zip(("collars.csv", Utf8(col.Replace(",2024,Example Mines Ltd", ",2026,").Replace("EX-24", "EX-26P")))), "example-planned.zip", "application/zip");
                string sur = "hole,depth,azimuth,dip\nEX-24-001,0,0,-55\nEX-24-001,100,2,-53\nEX-24-001,250,5,-50\nEX-24-002,0,350,-60\nEX-24-002,150,352,-58\nEX-24-002,300,355,-55\n";
                var asy = new StringBuilder("hole,from,to,sample,au_gpt\n"); var rnd = new Random(3); int sno = 5000;
                foreach (var h in new[] { "EX-24-001", "EX-24-002" }) for (double d = 60; d < 200; d += 1.5)
                    asy.AppendLine($"{h},{F(d)},{F(d + 1.5)},EX{sno++},{(rnd.NextDouble() < .1 ? (rnd.NextDouble() * 6).ToString("0.00", CultureInfo.InvariantCulture) : "0.01")}");
                string itv = "hole,from,to,code,description\nEX-24-001,0,12,OB,overburden\nEX-24-001,12,140,MV,mafic volcanic\nEX-24-001,140,250,SYN,syenite\nEX-24-002,0,9,OB,overburden\nEX-24-002,9,300,MV,mafic volcanic\n";
                return (Zip(("collars.csv", Utf8(col)), ("surveys.csv", Utf8(sur)), ("assays.csv", Utf8(asy.ToString())), ("intervals.csv", Utf8(itv))), "example-holes.zip", "application/zip");
            }
            case "picture":
            {
                const int W = 64, H = 64; var px = new byte[W * H * 4];
                for (int y = 0; y < H; y++) for (int x = 0; x < W; x++)
                {
                    double r = Math.Sqrt((x - 32.0) * (x - 32) + (y - 30.0) * (y - 30)) / 32; int k = (y * W + x) * 4;
                    px[k] = (byte)Math.Clamp(255 * (1.2 - r), 0, 255); px[k + 1] = (byte)Math.Clamp(160 * (1 - Math.Abs(r - .5) * 2), 0, 255); px[k + 2] = (byte)Math.Clamp(255 * r, 0, 255); px[k + 3] = 200;
                }
                var (s0, w0) = Utm.To(e0 - 300, n0 - 300, zone); var (s1, w1) = Utm.To(e0 + 300, n0 + 300, zone);
                var j = new JsonObject { ["bounds"] = new JsonArray(Math.Round(w0, 6), Math.Round(s0, 6), Math.Round(w1, 6), Math.Round(s1, 6)), ["title"] = "EXAMPLE picture, made up" };
                return (Zip(("example.png", EncodePngRgba(W, H, px)), ("bounds.json", Utf8(j.ToJsonString()))), "example-picture.zip", "application/zip");
            }
            case "photos":
            {
                Bitmap(out var a, 200, 133, (x, y) => ((byte)(90 + x / 3), (byte)(110 + y / 2), (byte)150));
                Bitmap(out var b, 200, 133, (x, y) => ((byte)(60 + (x / 25 % 2) * 120), (byte)(60 + (x / 25 % 2) * 100), (byte)70));
                string csv = $"file,x,y,caption,taken,hole,from,to\nexample-outcrop.png,{e0 - 120},{n0 + 80},EXAMPLE outcrop photo,2024-07-14,,,\nexample-core.png,{e0 + 60},{n0 - 40},EXAMPLE core boxes 1-4,2024-08-02,EX-24-001,12.0,30.5\n";
                return (Zip(("photos.csv", Utf8(csv)), ("example-outcrop.png", a), ("example-core.png", b)), "example-photos.zip", "application/zip");
                static void Bitmap(out byte[] png, int w, int h, Func<int, int, (byte, byte, byte)> f)
                {
                    var px = new byte[w * h * 4];
                    for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) { var (r, g, bl) = f(x, y); int k = (y * w + x) * 4; px[k] = r; px[k + 1] = g; px[k + 2] = bl; px[k + 3] = 255; }
                    png = EncodePngRgba(w, h, px);
                }
            }
            case "model":
            {
                // two nested octahedra centred 100 m above sea level, under the middle of the grid
                string Obj(double rad, double z0)
                {
                    var o = new StringBuilder("# EXAMPLE shell, made up\n");
                    foreach (var (dx, dy, dz) in new[] { (1, 0, 0), (-1, 0, 0), (0, 1, 0), (0, -1, 0), (0, 0, 1), (0, 0, -1) })
                        o.AppendLine($"v {F(e0 + dx * rad)} {F(n0 + dy * rad)} {F(z0 + dz * rad * .6)}");
                    foreach (var (a, b, c) in new[] { (1, 3, 5), (3, 2, 5), (2, 4, 5), (4, 1, 5), (3, 1, 6), (2, 3, 6), (4, 2, 6), (1, 4, 6) }) o.AppendLine($"f {a} {b} {c}");
                    return o.ToString();
                }
                var idx = new JsonObject
                {
                    ["zone"] = zone,
                    ["shells"] = new JsonArray(new JsonObject { ["file"] = "outer.obj", ["name"] = "EXAMPLE weak", ["colour"] = "#fdae61", ["group"] = "Example", ["level"] = 1 },
                                               new JsonObject { ["file"] = "inner.obj", ["name"] = "EXAMPLE strong", ["colour"] = "#d7191c", ["group"] = "Example", ["level"] = 2 }),
                };
                return (Zip(("index.json", Utf8(idx.ToJsonString())), ("outer.obj", Utf8(Obj(220, 100))), ("inner.obj", Utf8(Obj(110, 100)))), "example-model.zip", "application/zip");
            }
        }
        throw new InvalidDataException("No sample for that kind.");
    }

    // ---- check without saving

    public sealed record CheckResult(bool Ok, string Note, int Count, string? Box, List<string> Warnings, List<string> Good);

    /// <summary>Reads an upload as SaveAsync would, saves nothing, and lists what would go in and what looks wrong (far from the set's ground, holes without
    /// a path or assays, lines without names, samples without a result column, a long thin box that hints at swapped columns).</summary>
    public static async Task<CheckResult> CheckAsync(AppDbContext db, int setId, string path, string fileName, string kind, int zone, CancellationToken ct)
    {
        Read read;
        try { read = ReadFile(path, fileName, zone, kind); }
        catch (Exception ex) when (ex is InvalidDataException or System.Text.Json.JsonException or FormatException or System.Xml.XmlException or IndexOutOfRangeException or KeyNotFoundException or InvalidOperationException)
        { return new(false, ex is InvalidDataException ? ex.Message : "The file couldn't be read: " + ex.Message, 0, null, [], []); }

        var warn = new List<string>(); var good = new List<string>();
        var box = new Envelope(); foreach (var f in read.Features) box.ExpandToInclude(f.Shape.EnvelopeInternal);
        string? boxText = box.IsNull ? null : $"{box.MinY:0.0000}, {box.MinX:0.0000} to {box.MaxY:0.0000}, {box.MaxX:0.0000} (about {Km(box.Width * Math.Cos(box.Centre.Y * Math.PI / 180)):0.#} x {Km(box.Height):0.#} km)";
        static double Km(double deg) => deg * 111.32;

        // near the set's own ground?
        var own = await db.HighlightProperties.AsNoTracking().Where(p => p.SetId == setId && !p.IsNeighbour && p.Outline != null).Select(p => p.Outline!).ToListAsync(ct);
        if (own.Count > 0 && !box.IsNull)
        {
            var c = new Point(box.Centre) { SRID = 4326 };
            var d = own.Min(o => { var q = o.Copy(); q.SRID = 4326; return q.Distance(c); });
            var km = Km(d) * Math.Cos(box.Centre.Y * Math.PI / 180) * 0.5 + Km(d) * 0.5;   // rough: degrees east and north mixed
            if (km > 25)
            {
                // a UTM file read with the form's zone: would another zone put it on the ground?
                string? better = null;
                if (read.Note.Contains("zone from the form"))
                    foreach (var z in new[] { 15, 16, 17, 18 }.Where(z => z != zone))
                    {
                        try
                        {
                            var r2 = ReadFile(path, fileName, z, kind); var b2 = new Envelope(); foreach (var f in r2.Features) b2.ExpandToInclude(f.Shape.EnvelopeInternal);
                            var c2 = new Point(b2.Centre) { SRID = 4326 };
                            if (own.Min(o => { var q = o.Copy(); q.SRID = 4326; return q.Distance(c2); }) * 111.32 < 25) { better = $" With UTM zone {z} it sits on the set's ground: pick zone {z} in the form."; break; }
                        }
                        catch (Exception) { }
                    }
                warn.Add($"The middle of the file is about {km:N0} km from this set's own ground." + (better ?? $" If the file is in UTM, check the zone (form: {zone}) and that easting and northing aren't swapped."));
            }
            else good.Add(km < 0.5 ? "It sits on this set's own ground." : $"It sits about {km:0.#} km from this set's own ground.");
        }
        if (!box.IsNull && box.Width > 0 && box.Height > 0)
        {
            var wkm = Km(box.Width * Math.Cos(box.Centre.Y * Math.PI / 180)); var hkm = Km(box.Height);
            if (wkm > 60 || hkm > 60) warn.Add($"It spreads over {wkm:N0} x {hkm:N0} km: a stray point or a row with a bad number can do that.");
        }

        var props = read.Features.Select(f => f.Props is null ? null : JsonNode.Parse(f.Props) as JsonObject).ToList();
        switch (kind)
        {
            case "holes" or "planned" when props.Any(p => p is not null):
            {
                int noPath = props.Count(p => p?["path"] is null), withAssays = props.Count(p => p?["assays"] is JsonArray a && a.Count > 0);
                int assays = props.Sum(p => (p?["assays"] as JsonArray)?.Count ?? 0), logs = props.Count(p => p?["logs"] is JsonArray l && l.Count > 0);
                if (noPath > 0) warn.Add($"{noPath:N0} of {read.Features.Count:N0} holes have no path (no survey, and no length with dip and azimuth on the collar): they show as a collar only.");
                if (kind == "holes")
                {
                    if (withAssays == 0) warn.Add("No assays joined to any hole: check the assay file's name has \"assay\" in it and its hole ids match the collars'.");
                    else good.Add($"{assays:N0} assay results on {withAssays:N0} holes.");
                    if (logs > 0) good.Add($"Logs on {logs:N0} holes.");
                }
                break;
            }
            case "gridlines":
            {
                var lines = read.Features.Count(f => f.Shape is LineString); var named = read.Features.Count(f => f.Shape is LineString && !string.IsNullOrWhiteSpace(f.Name));
                if (lines == 0) warn.Add("No lines found: grid lines should be lines, not points (a CSV needs a line column).");
                else if (named < lines) warn.Add($"{lines - named:N0} of {lines:N0} lines have no name, so they get no chainage label (name them 1600E, 200N, Baseline).");
                else good.Add($"All {lines:N0} lines are named.");
                if (!read.Features.Any(f => f.Name is { } n && n.StartsWith("base", StringComparison.OrdinalIgnoreCase))) warn.Add("No line named Baseline..., so no station marks are drawn along the lines.");
                break;
            }
            case "samples":
            {
                var keys = props.Where(p => p is not null).SelectMany(p => p!.Select(kv => kv.Key)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                var res = keys.Where(k => Regex.IsMatch(k, @"^(au|ag|cu|zn|ni|co|pb|mo)(_|$)", RegexOptions.IgnoreCase)).ToList();
                if (res.Count == 0) warn.Add("No result column found (au_ppb, au_gpt, cu_pct ...): the samples will show without colours.");
                else good.Add("Results read from: " + string.Join(", ", res) + ".");
                if (read.Features.Count(f => f.Shape is Point) < read.Features.Count) warn.Add("Some rows became lines, not points: a column called line joins points into lines.");
                break;
            }
        }
        if (read.Features.Count > 1 && read.Features.Select(f => f.Shape.Centroid.Coordinate).Distinct().Count() == 1) warn.Add("Every shape is at the same spot.");
        return new(true, read.Note, read.Features.Count, boxText, warn, good);
    }
}
