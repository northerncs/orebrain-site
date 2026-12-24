using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;
using OreBrain.Data;

namespace OreBrain.Services;

/// <summary>A highlight set's own data (import plan stage A, 2026-12-23; Graham: "can each company load their own grid lines").
/// Reads an uploaded file (GeoJSON, KML/KMZ, zipped shapefile, DXF, CSV) into SetFeatures, in lon/lat or UTM (zone from the file, else the form);
/// serves them only to logins granted that set (and Admins), Admin-only datasets to Admins only. Admin page: Pages/Admin/SetData.</summary>
public static partial class SetData
{
    // Kinds and the /map rail menu each is shown under (2026-12-23, Kirkland Gold sample import: the rail's 8 menus are Targets, Minerals, Drilling,
    // Surveys, Geology, Land, Access, Base Maps). The kind also says how a file is read: "holes" and "planned" = a drill-hole zip, "picture" = a gridded image zip.
    public static readonly (string Key, string Text, string Menu)[] Kinds =
    [
        ("gridlines", "Grid and cut lines", "Surveys"),
        ("survey", "Survey lines, readings, anomalies, conductors", "Surveys"),
        ("picture", "Survey picture (gridded image: .zip with the image + its bounds)", "Surveys"),
        ("readings", "Survey readings (CSV of points with a value, gridded into a picture here; can be merged)", "Surveys"),
        ("holes", "Drill holes (.zip of collars, surveys, assays CSV)", "Drilling"),
        ("planned", "Planned holes (.zip of collars CSV, or points)", "Drilling"),
        ("samples", "Samples with results (rock, soil, channel)", "Minerals"),
        ("showings", "Showings and occurrences", "Minerals"),
        ("geology", "Geology (outcrops, contacts, veins, structures)", "Geology"),
        ("targets", "Targets", "Targets"),
        ("land", "Land (claim blocks, boundaries)", "Land"),
        ("access", "Access (trails, roads, pads, camps)", "Access"),
        ("photos", "Photos and core photos (.zip of pictures + a CSV: file, x, y, caption; hole, from, to for core)", "Drilling"),
        ("model", "3D model (shells: .zip of .obj in UTM, or kirklandgold.com's .bin + index.json)", "Surveys"),
        ("shapes", "Other lines and shapes", "Other"),
        ("points", "Other points and labels", "Other"),
    ];
    public static string KindText(string k) => Kinds.FirstOrDefault(x => x.Key == k).Text ?? k;
    public static string MenuOf(string k) => Kinds.FirstOrDefault(x => x.Key == k).Menu ?? "Other";
    static readonly GeometryFactory Gf = new(new PrecisionModel(), 4326);
    const int MaxFeatures = 50_000;

    public static string Folder(IWebHostEnvironment env, int setId) => Path.Combine(env.ContentRootPath, "App_Data", "set-data", setId.ToString());

    // ---- who may see what
    static bool IsAdmin(HttpContext h) => h.User.IsInRole(Seeder.AdminRole);

    /// <summary>The set's datasets this visitor may see: none without a grant to the set ("everyone signed in" sets don't open them), Admin-only ones to Admins.</summary>
    public static async Task<List<SetDataset>> VisibleAsync(HttpContext h, AppDbContext db, int setId)
    {
        if (!await HighlightSets.CanSeeDocsAsync(h, db, setId)) return [];
        var admin = IsAdmin(h);
        return await db.SetDatasets.AsNoTracking().Where(d => d.SetId == setId && !d.Hidden && (admin || d.Audience == "set"))
            .OrderBy(d => d.Kind).ThenBy(d => d.Name).ThenBy(d => d.Label).ToListAsync();
    }

    public static void Map(WebApplication app)
    {
        // one dataset's shapes as GeoJSON, lon/lat, for /map and the 3D view
        app.MapGet("/api/setdata/{id:int}", async (int id, HttpContext h, AppDbContext db) =>
        {
            var d = await db.SetDatasets.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
            if (d is null || d.Hidden || !await HighlightSets.CanSeeDocsAsync(h, db, d.SetId) || (d.Audience != "set" && !IsAdmin(h))) return Results.NotFound();
            var feats = await db.SetFeatures.AsNoTracking().Where(f => f.DatasetId == id).Select(f => new { f.Name, f.Shape, f.Props }).ToListAsync();
            var arr = new JsonArray();
            foreach (var f in feats)
                if (Geo(f.Shape) is { } g)
                {
                    var p = new JsonObject { ["name"] = f.Name };
                    // the file's other columns (a sample's Au, a hole's path and assays) under "p": same audience as the dataset itself
                    if (f.Props is { Length: > 1 } && f.Props[0] == '{') try { p["p"] = JsonNode.Parse(f.Props); } catch (JsonException) { }
                    arr.Add(new JsonObject { ["type"] = "Feature", ["properties"] = p, ["geometry"] = g });
                }
            h.Response.Headers.CacheControl = "private, max-age=60";
            return Results.Json(new JsonObject { ["type"] = "FeatureCollection", ["name"] = d.Name, ["label"] = d.Label, ["kind"] = d.Kind, ["colour"] = d.Colour, ["source"] = d.Source,
                ["bounds"] = new JsonArray(d.W, d.S, d.E, d.N), ["features"] = arr });
        }).RequireAuthorization("DataRoom");

        // one shell of a 3D model (stage D), through the same access check
        app.MapGet("/api/setdata/{id:int}/shell/{n:int}", async (int id, int n, HttpContext h, AppDbContext db, IWebHostEnvironment env) =>
        {
            var d = await db.SetDatasets.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
            if (d is null || d.Hidden || d.Kind != "model" || !await HighlightSets.CanSeeDocsAsync(h, db, d.SetId) || (d.Audience != "set" && !IsAdmin(h))) return Results.NotFound();
            var f = Path.Combine(Folder(env, d.SetId), $"{d.Id}-shell-{n}.bin");
            if (n < 0 || !File.Exists(f)) return Results.NotFound();
            h.Response.Headers.CacheControl = "private, max-age=3600";
            return Results.File(f, "application/octet-stream");
        }).RequireAuthorization("DataRoom");

        app.MapGet("/api/setdata/{id:int}/slice/{n:int}", async (int id, int n, HttpContext h, AppDbContext db, IWebHostEnvironment env) =>
        {
            var d = await db.SetDatasets.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
            if (d is null || d.Hidden || d.Kind != "model" || n < 0 || !await HighlightSets.CanSeeDocsAsync(h, db, d.SetId) || (d.Audience != "set" && !IsAdmin(h))) return Results.NotFound();
            var dir = Folder(env, d.SetId);
            var f = Directory.Exists(dir) ? Directory.GetFiles(dir, $"{d.Id}-slice-{n}.*").FirstOrDefault() : null;
            if (f is null) return Results.NotFound();
            h.Response.Headers.CacheControl = "private, max-age=3600";
            return Results.File(f, Path.GetExtension(f).ToLowerInvariant() switch { ".png" => "image/png", ".jpg" or ".jpeg" => "image/jpeg", _ => "image/webp" });
        }).RequireAuthorization("DataRoom");

        // a photo (s=t thumbnail, else the 1600 px web copy), through the same access check (Services/SetDataPhotos.cs)
        app.MapGet("/api/setdata/{id:int}/photo/{n:int}", async (int id, int n, string? s, HttpContext h, AppDbContext db, IWebHostEnvironment env) =>
        {
            var d = await db.SetDatasets.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
            if (d is null || d.Hidden || d.Kind != "photos" || n < 0 || !await HighlightSets.CanSeeDocsAsync(h, db, d.SetId) || (d.Audience != "set" && !IsAdmin(h))) return Results.NotFound();
            var f = Path.Combine(Folder(env, d.SetId), $"{d.Id}-photo-{n}-{(s == "t" ? "t" : "w")}.jpg");
            if (!File.Exists(f)) return Results.NotFound();
            h.Response.Headers.CacheControl = "private, max-age=86400";
            return Results.File(f, "image/jpeg");
        }).RequireAuthorization("DataRoom");

        // a survey picture's image, through the same access check (never from wwwroot)
        app.MapGet("/api/setdata/{id:int}/image", async (int id, HttpContext h, AppDbContext db, IWebHostEnvironment env) =>
        {
            var d = await db.SetDatasets.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
            if (d is null || d.Hidden || d.Kind != "picture" || !await HighlightSets.CanSeeDocsAsync(h, db, d.SetId) || (d.Audience != "set" && !IsAdmin(h))) return Results.NotFound();
            var f = Path.Combine(Folder(env, d.SetId), $"{d.Id}-image");
            var img = Directory.Exists(Path.GetDirectoryName(f)) ? Directory.GetFiles(Path.GetDirectoryName(f)!, $"{d.Id}-image.*").FirstOrDefault() : null;
            if (img is null) return Results.NotFound();
            h.Response.Headers.CacheControl = "private, max-age=3600";
            var type = Path.GetExtension(img).ToLowerInvariant() switch { ".png" => "image/png", ".jpg" or ".jpeg" => "image/jpeg", _ => "image/webp" };
            return Results.File(img, type);
        }).RequireAuthorization("DataRoom");
    }

    static JsonNode Pt(Coordinate c) => new JsonArray(Math.Round(c.X, 6), Math.Round(c.Y, 6));
    static JsonArray Line(Coordinate[] cs) => new(cs.Select(Pt).ToArray());
    static JsonObject? Geo(Geometry g) => g switch
    {
        Point p => new JsonObject { ["type"] = "Point", ["coordinates"] = Pt(p.Coordinate) },
        LineString l => new JsonObject { ["type"] = "LineString", ["coordinates"] = Line(l.Coordinates) },
        Polygon p => new JsonObject { ["type"] = "Polygon", ["coordinates"] = new JsonArray(new[] { p.Shell }.Concat(p.Holes).Select(r => (JsonNode)Line(r.Coordinates)).ToArray()) },
        _ => null,
    };

    // ---- reading a file
    public sealed record Read(List<(Geometry Shape, string? Name, string? Props)> Features, string Note, (byte[] Bytes, string Ext)? Image = null)
    { public List<byte[]>? Shells { get; init; } public List<(byte[] Bytes, string Ext)>? Slices { get; init; } public List<(byte[] Web, byte[] Thumb)>? Photos { get; init; } }   // a 3D model's shells (Services/SetDataModels.cs)

    /// <summary>Reads the file into lon/lat shapes (multi-shapes split into one feature each). zone = the UTM zone to use when the file gives none.</summary>
    public static Read ReadFile(string path, string fileName, int zone, string kind = "shapes")
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        if (ext == ".zip" && kind is "holes" or "planned" && HasCsv(path, "collar")) return ReadHoles(path, zone);
        if (ext == ".zip" && kind is "holes" && !HasShp(path)) throw new InvalidDataException("A drill-hole .zip needs a CSV with \"collar\" in its file name (and surveys / assays / intervals CSVs beside it).");
        if (ext == ".zip" && kind == "picture") return ReadPicture(path, zone);
        if (kind == "photos") return ext == ".zip" ? ReadPhotos(path, zone) : throw new InvalidDataException("Photos come as a .zip of pictures with a CSV saying where each was taken.");   // Services/SetDataPhotos.cs
        if (ext == ".zip" && kind == "model") return ReadModel(path, zone);   // 3D shells (Services/SetDataModels.cs, stage D)
        if (kind == "readings") return ReadReadingsPicture(path, fileName, zone);   // gridded here (Services/SetDataGrid.cs, stage C)
        var raw = new List<(Geometry, string?, string?)>(); string fmt; int? fileZone = null; string? crs = null;
        switch (ext)
        {
            case ".geojson" or ".json": fmt = "GeoJSON"; (fileZone, crs) = GeoJsonRead(File.ReadAllText(path), raw); break;
            case ".kml": fmt = "KML"; KmlRead(XDocument.Load(path), raw); crs = "lonlat"; break;
            case ".kmz":
                fmt = "KMZ";
                using (var z = ZipFile.OpenRead(path))
                {
                    var k = z.Entries.FirstOrDefault(e => e.FullName.EndsWith(".kml", StringComparison.OrdinalIgnoreCase)) ?? throw new InvalidDataException("No .kml inside the .kmz.");
                    using var s = k.Open(); KmlRead(XDocument.Load(s), raw); crs = "lonlat";
                }
                break;
            case ".zip": fmt = "shapefile"; (fileZone, crs) = ShpRead(path, raw); break;
            case ".dxf": fmt = "DXF"; DxfRead(File.ReadAllLines(path), raw); break;
            case ".csv" or ".txt": fmt = "CSV"; CsvRead(File.ReadAllLines(path), raw); break;
            default: throw new InvalidDataException("Use GeoJSON, KML/KMZ, a zipped shapefile (.zip with .shp, .dbf, .prj), DXF or CSV.");
        }
        if (raw.Count == 0) throw new InvalidDataException("No lines, shapes or points found in the file.");
        if (raw.Count > MaxFeatures) throw new InvalidDataException($"{raw.Count:N0} shapes: more than the {MaxFeatures:N0} one upload may hold. Split the file.");

        // lon/lat or UTM: by the numbers themselves, then the zone from the file, else the form
        var all = raw.SelectMany(r => r.Item1.Coordinates).ToList();
        bool lonlat = crs == "lonlat" || all.All(c => Math.Abs(c.X) <= 180 && Math.Abs(c.Y) <= 90);
        string note;
        if (lonlat)
        {
            if (all.Any(c => c.X > 0 && c.Y < 0)) throw new InvalidDataException("The coordinates look like latitude, longitude the wrong way round (Ontario's longitudes are negative).");
            note = "longitude / latitude";
        }
        else
        {
            if (crs == "nad27") throw new InvalidDataException("The file says NAD27. Export it in NAD83 (or WGS84): NAD27 sits about 200 m off in Ontario.");
            var zz = fileZone ?? zone;
            if (zz is < 14 or > 18) throw new InvalidDataException("Pick the UTM zone (Ontario is 15, 16, 17 or 18).");
            if (all.All(c => c.Y is >= 150_000 and <= 850_000 && c.X is >= 4_600_000 and <= 6_800_000))
                throw new InvalidDataException("Easting and northing look the wrong way round (the x column holds numbers like 5,300,000, which are northings). Swap the column names.");
            if (all.Any(c => c.X is < 150_000 or > 850_000 || c.Y is < 4_600_000 or > 6_800_000))
                throw new InvalidDataException("These numbers are neither longitude / latitude nor UTM in Ontario. A local grid (e.g. 3400E, 200N) has to be exported in UTM first.");
            foreach (var (g, _, _) in raw) { g.Apply(new ToLonLat(zz)); g.GeometryChanged(); }
            note = $"UTM zone {zz} NAD83{(fileZone is null ? " (zone from the form)" : " (zone from the file)")}";
        }
        var feats = raw.Select(r => (Fix(r.Item1), r.Item2, r.Item3)).Where(r => r.Item1 is not null && !r.Item1.IsEmpty).Select(r => (r.Item1!, r.Item2, r.Item3)).ToList();
        var lines = feats.Count(f => f.Item1 is LineString); var pts = feats.Count(f => f.Item1 is Point); var polys = feats.Count(f => f.Item1 is Polygon);
        return new Read(feats, $"{fmt}, {note}: {string.Join(", ", new[] { (lines, "line"), (polys, "shape"), (pts, "point") }.Where(x => x.Item1 > 0).Select(x => $"{x.Item1:N0} {x.Item2}{(x.Item1 == 1 ? "" : "s")}"))}");
    }

    static bool HasShp(string zipPath) { using var z = ZipFile.OpenRead(zipPath); return z.Entries.Any(e => e.Name.EndsWith(".shp", StringComparison.OrdinalIgnoreCase)); }

    sealed class ToLonLat(int zone) : ICoordinateSequenceFilter
    {
        public void Filter(CoordinateSequence seq, int i) { var (la, lo) = Utm.To(seq.GetX(i), seq.GetY(i), zone); seq.SetX(i, lo); seq.SetY(i, la); }
        public bool Done => false;
        public bool GeometryChanged => true;
    }

    static Geometry? Fix(Geometry g)
    {
        g.SRID = 4326;
        if (g is Polygon p && !p.IsValid) g = p.Buffer(0) is Polygon q ? q : g;
        return g;
    }

    static void Add(List<(Geometry, string?, string?)> raw, Geometry? g, string? name, string? props)
    {
        if (g is null || g.IsEmpty) return;
        name = string.IsNullOrWhiteSpace(name) ? null : name.Trim()[..Math.Min(200, name.Trim().Length)];
        if (g is GeometryCollection c) { foreach (var x in c.Geometries) Add(raw, x, name, props); return; }
        raw.Add((g, name, props));
    }

    static readonly string[] NameKeys = ["name", "label", "line", "line_name", "linename", "line_id", "id", "text", "title", "grid_line", "station"];
    static string? NameOf(IEnumerable<(string K, string? V)> attrs)
    {
        var d = attrs.Where(a => !string.IsNullOrWhiteSpace(a.V)).GroupBy(a => a.K.ToLowerInvariant()).ToDictionary(g => g.Key, g => g.First().V);
        foreach (var k in NameKeys) if (d.TryGetValue(k, out var v)) return v;
        return null;
    }

    // GeoJSON: Feature / FeatureCollection / bare geometry; "crs" (old style) names the zone when projected
    static (int?, string?) GeoJsonRead(string text, List<(Geometry, string?, string?)> raw)
    {
        using var doc = JsonDocument.Parse(text);
        var root = doc.RootElement; int? zone = null; string? crs = null;
        if (root.TryGetProperty("crs", out var c) && c.ToString() is var cs) (zone, crs) = CrsOf(cs);
        void One(JsonElement f)
        {
            var geom = f.TryGetProperty("geometry", out var g) ? g : f;
            var props = f.TryGetProperty("properties", out var p) && p.ValueKind == JsonValueKind.Object ? p : default;
            var attrs = props.ValueKind == JsonValueKind.Object ? props.EnumerateObject().Select(x => (x.Name, x.Value.ValueKind == JsonValueKind.String ? x.Value.GetString() : x.Value.ValueKind is JsonValueKind.Number ? x.Value.ToString() : null)).ToList() : [];
            Add(raw, Shape(geom), NameOf(attrs), props.ValueKind == JsonValueKind.Object ? props.GetRawText() : null);
        }
        if (root.TryGetProperty("features", out var fs)) foreach (var f in fs.EnumerateArray()) One(f); else One(root);
        return (zone, crs);
    }
    static Coordinate C(JsonElement a) => new(a[0].GetDouble(), a[1].GetDouble());
    static Coordinate[] Cs(JsonElement a) => a.EnumerateArray().Select(C).ToArray();
    static Geometry? Shape(JsonElement g)
    {
        if (g.ValueKind != JsonValueKind.Object || !g.TryGetProperty("type", out var t)) return null;
        var co = g.TryGetProperty("coordinates", out var x) ? x : default;
        Polygon Poly(JsonElement p) { var rs = p.EnumerateArray().Select(r => Gf.CreateLinearRing(Close(Cs(r)))).ToArray(); return Gf.CreatePolygon(rs[0], rs.Skip(1).ToArray()); }
        return t.GetString() switch
        {
            "Point" => Gf.CreatePoint(C(co)),
            "MultiPoint" => Gf.CreateMultiPoint(co.EnumerateArray().Select(p => Gf.CreatePoint(C(p))).ToArray()),
            "LineString" => Gf.CreateLineString(Cs(co)),
            "MultiLineString" => Gf.CreateMultiLineString(co.EnumerateArray().Select(l => Gf.CreateLineString(Cs(l))).ToArray()),
            "Polygon" => Poly(co),
            "MultiPolygon" => Gf.CreateMultiPolygon(co.EnumerateArray().Select(Poly).ToArray()),
            "GeometryCollection" => Gf.CreateGeometryCollection(g.GetProperty("geometries").EnumerateArray().Select(Shape).OfType<Geometry>().ToArray()),
            _ => null,
        };
    }
    static Coordinate[] Close(Coordinate[] r) => r.Length > 0 && !r[0].Equals2D(r[^1]) ? [.. r, r[0].Copy()] : r;

    /// <summary>A CRS text (GeoJSON crs, .prj) → UTM zone and datum: EPSG 269xx / 326xx / 2955-2961 (NAD83 CSRS) / 267xx (NAD27), or "zone 17N" words.</summary>
    static (int?, string?) CrsOf(string s)
    {
        if (Regex.IsMatch(s, @"CRS84|EPSG::?4326|EPSG::?4269|GEOGCS", RegexOptions.IgnoreCase) && !Regex.IsMatch(s, "PROJCS", RegexOptions.IgnoreCase)) return (null, "lonlat");
        var nad27 = Regex.IsMatch(s, @"NAD.?27|North_American_1927|EPSG::?267\d\d", RegexOptions.IgnoreCase);
        if (Regex.Match(s, @"EPSG::?(?:269|326|267)(\d\d)") is { Success: true } m) return (int.Parse(m.Groups[1].Value), nad27 ? "nad27" : "utm");
        if (Regex.Match(s, @"EPSG::?29(5[5-9]|6[01])") is { Success: true } c) return (int.Parse(c.Groups[1].Value) - 2955 + 12, "utm");   // 2955 = zone 12 ... 2961 = zone 18
        if (Regex.Match(s, @"zone[_ ]?(\d{1,2})\s*N", RegexOptions.IgnoreCase) is { Success: true } z) return (int.Parse(z.Groups[1].Value), nad27 ? "nad27" : "utm");
        return (null, nad27 ? "nad27" : null);
    }

    static void KmlRead(XDocument x, List<(Geometry, string?, string?)> raw)
    {
        static Coordinate[] Kc(string? t) => (t ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split(',')).Where(p => p.Length >= 2).Select(p => new Coordinate(double.Parse(p[0], CultureInfo.InvariantCulture), double.Parse(p[1], CultureInfo.InvariantCulture))).ToArray();
        foreach (var pm in x.Descendants().Where(e => e.Name.LocalName == "Placemark"))
        {
            var name = pm.Elements().FirstOrDefault(e => e.Name.LocalName == "name")?.Value;
            foreach (var g in pm.Descendants())
            {
                var cs = g.Elements().FirstOrDefault(e => e.Name.LocalName == "coordinates")?.Value;
                switch (g.Name.LocalName)
                {
                    case "Point": Add(raw, Gf.CreatePoint(Kc(cs).FirstOrDefault() ?? new Coordinate()), name, null); break;
                    case "LineString": var l = Kc(cs); if (l.Length >= 2) Add(raw, Gf.CreateLineString(l), name, null); break;
                    case "Polygon":
                        var outer = g.Descendants().FirstOrDefault(e => e.Name.LocalName == "outerBoundaryIs")?.Descendants().FirstOrDefault(e => e.Name.LocalName == "coordinates")?.Value;
                        var r = Close(Kc(outer)); if (r.Length >= 4) Add(raw, Gf.CreatePolygon(r), name, null); break;
                }
            }
        }
    }

    static (int?, string?) ShpRead(string zipPath, List<(Geometry, string?, string?)> raw)
    {
        var dir = Path.Combine(Path.GetTempPath(), "ob-shp-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            using (var z = ZipFile.OpenRead(zipPath))
                foreach (var e in z.Entries.Where(e => Regex.IsMatch(e.Name, @"\.(shp|shx|dbf|prj|cpg)$", RegexOptions.IgnoreCase)))
                    e.ExtractToFile(Path.Combine(dir, e.Name), true);   // (Name only: no folders from the zip)
            var shps = Directory.GetFiles(dir, "*.shp");
            if (shps.Length == 0) throw new InvalidDataException("No .shp inside the zip.");
            int? zone = null; string? crs = null;
            foreach (var shp in shps)
            {
                var prj = Path.ChangeExtension(shp, ".prj");
                if (File.Exists(prj)) { var (zz, cc) = CrsOf(File.ReadAllText(prj)); zone ??= zz; crs ??= cc; }
                foreach (var f in NetTopologySuite.IO.Esri.Shapefile.ReadAllFeatures(shp))
                {
                    var attrs = f.Attributes?.GetNames().Select(n => (n, f.Attributes[n]?.ToString())).ToList() ?? [];
                    Add(raw, f.Geometry, NameOf(attrs), JsonSerializer.Serialize(attrs.ToDictionary(a => a.n, a => a.Item2)));
                }
            }
            return (zone, crs);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    /// <summary>ASCII DXF, ENTITIES only: LINE, LWPOLYLINE, POLYLINE/VERTEX, POINT, TEXT/MTEXT (as labelled points). The layer name is kept.</summary>
    static void DxfRead(string[] lines, List<(Geometry, string?, string?)> raw)
    {
        var pairs = new List<(int Code, string Val)>();
        for (int i = 0; i + 1 < lines.Length; i += 2) if (int.TryParse(lines[i].Trim(), out var code)) pairs.Add((code, lines[i + 1].Trim())); else i--;
        int at = pairs.FindIndex(p => p.Code == 2 && p.Val == "ENTITIES"); if (at < 0) throw new InvalidDataException("No ENTITIES section: is this a binary DXF? Save it as ASCII DXF.");
        static double D(string s) => double.Parse(s, CultureInfo.InvariantCulture);
        string? type = null; var ent = new List<(int Code, string Val)>(); List<Coordinate>? poly = null; string? polyLayer = null; bool polyClosed = false;
        void Flush()
        {
            if (type is null) return;
            string? layer = ent.FirstOrDefault(p => p.Code == 8).Val; var props = layer is null ? null : JsonSerializer.Serialize(new { layer });
            double V(int c) => ent.Where(p => p.Code == c).Select(p => D(p.Val)).FirstOrDefault();
            switch (type)
            {
                case "LINE": Add(raw, Gf.CreateLineString([new(V(10), V(20)), new(V(11), V(21))]), null, props); break;
                case "POINT": Add(raw, Gf.CreatePoint(new Coordinate(V(10), V(20))), null, props); break;
                case "TEXT" or "MTEXT":
                    var t = ent.FirstOrDefault(p => p.Code == 1).Val; if (type == "MTEXT") t = Regex.Replace(t ?? "", @"\\[A-Za-z][^;]*;|[{}]", "");
                    Add(raw, Gf.CreatePoint(new Coordinate(V(10), V(20))), t, props); break;
                case "LWPOLYLINE":
                    var xs = ent.Where(p => p.Code == 10).Select(p => D(p.Val)).ToList(); var ys = ent.Where(p => p.Code == 20).Select(p => D(p.Val)).ToList();
                    var pts = xs.Zip(ys, (x, y) => new Coordinate(x, y)).ToList();
                    if ((int.TryParse(ent.FirstOrDefault(p => p.Code == 70).Val, out var fl) ? fl : 0) % 2 == 1 && pts.Count > 2) pts.Add(pts[0].Copy());
                    if (pts.Count >= 2) Add(raw, Gf.CreateLineString(pts.ToArray()), null, props); break;
                case "POLYLINE": poly = []; polyLayer = props; polyClosed = (int.TryParse(ent.FirstOrDefault(p => p.Code == 70).Val, out var f2) ? f2 : 0) % 2 == 1; break;
                case "VERTEX": poly?.Add(new Coordinate(V(10), V(20))); break;
                case "SEQEND":
                    if (poly is { Count: >= 2 }) { if (polyClosed && poly.Count > 2) poly.Add(poly[0].Copy()); Add(raw, Gf.CreateLineString(poly.ToArray()), null, polyLayer); }
                    poly = null; break;
            }
        }
        for (int i = at + 1; i < pairs.Count; i++)
        {
            var (code, val) = pairs[i];
            if (code == 0) { Flush(); type = val; ent.Clear(); if (val is "ENDSEC" or "EOF") break; }
            else ent.Add((code, val));
        }
    }

    /// <summary>CSV with a header: x/east/easting/lon/longitude and y/north/northing/lat/latitude columns; a line/name column joins rows into lines (in file order), else points.</summary>
    static void CsvRead(string[] lines, List<(Geometry, string?, string?)> raw)
    {
        if (lines.Length < 2) return;
        var sep = lines[0].Contains('\t') ? '\t' : lines[0].Contains(';') && !lines[0].Contains(',') ? ';' : ',';
        var head = lines[0].Split(sep).Select(h => h.Trim().Trim('"').ToLowerInvariant()).ToList();
        int Col(params string[] names) => head.FindIndex(h => names.Contains(h));
        int xi = Col("x", "east", "easting", "e", "lon", "long", "longitude"), yi = Col("y", "north", "northing", "n", "lat", "latitude"), li = Col("line", "line_name", "linename", "line_id"), ni = Col("name", "label", "id", "station");
        if (xi < 0 || yi < 0) throw new InvalidDataException("The CSV needs a header with x / easting / longitude and y / northing / latitude columns.");
        var rows = lines.Skip(1).Select(l => l.Split(sep).Select(v => v.Trim().Trim('"')).ToArray())
            .Where(r => r.Length > Math.Max(xi, yi) && double.TryParse(r[xi], NumberStyles.Float, CultureInfo.InvariantCulture, out _) && double.TryParse(r[yi], NumberStyles.Float, CultureInfo.InvariantCulture, out _)).ToList();
        Coordinate P(string[] r) => new(double.Parse(r[xi], CultureInfo.InvariantCulture), double.Parse(r[yi], CultureInfo.InvariantCulture));
        if (li >= 0)
            foreach (var g in rows.GroupBy(r => r.Length > li ? r[li] : ""))
            { var pts = g.Select(P).ToArray(); if (pts.Length >= 2) Add(raw, Gf.CreateLineString(pts), g.Key, null); else Add(raw, Gf.CreatePoint(pts[0]), g.Key, null); }
        else foreach (var r in rows) Add(raw, Gf.CreatePoint(P(r)), ni >= 0 && r.Length > ni ? r[ni] : null, RowProps(head, r, xi, yi, ni));
    }

    // ---- saving an upload
    public static async Task<SetDataset> SaveAsync(AppDbContext db, IWebHostEnvironment env, int setId, IFormFile file, string kind, string name, string? label,
        string audience, string colour, string? source, int zone, string? by, CancellationToken ct)
    {
        var dir = Folder(env, setId); Directory.CreateDirectory(dir);
        var safe = Regex.Replace(Path.GetFileName(file.FileName), @"[^\w.\-]+", "_");
        var tmp = Path.Combine(dir, "upload-" + Guid.NewGuid().ToString("N") + Path.GetExtension(safe));
        await using (var s = File.Create(tmp)) await file.CopyToAsync(s, ct);
        Read read;
        try { read = ReadFile(tmp, safe, zone, kind); }
        catch (Exception ex) when (ex is InvalidDataException or JsonException or FormatException or System.Xml.XmlException or IndexOutOfRangeException or KeyNotFoundException or InvalidOperationException)
        { File.Delete(tmp); throw new InvalidDataException(ex is InvalidDataException ? ex.Message : "The file couldn't be read: " + ex.Message); }
        var env2 = new Envelope(); foreach (var f in read.Features) env2.ExpandToInclude(f.Shape.EnvelopeInternal);
        var d = new SetDataset
        {
            SetId = setId, Kind = kind == "readings" ? "picture" : Kinds.Any(k => k.Key == kind) ? kind : "shapes", Name = string.IsNullOrWhiteSpace(name) ? Path.GetFileNameWithoutExtension(safe) : name.Trim(),
            Label = string.IsNullOrWhiteSpace(label) ? null : label.Trim(), Audience = audience == "admin" ? "admin" : "set",
            Colour = HighlightSets.CleanColour(colour) ?? "#ffffff", Source = string.IsNullOrWhiteSpace(source) ? null : Trunc(source.Trim(), 400), ReadNote = Trunc(read.Note, 400),
            Count = read.Features.Count, W = env2.MinX, S = env2.MinY, E = env2.MaxX, N = env2.MaxY, CreatedBy = by,
        };
        d.Features = read.Features.Select(f => new SetFeature { Shape = f.Shape, Name = f.Name, Props = f.Props }).ToList();
        db.SetDatasets.Add(d);
        await db.SaveChangesAsync(ct);
        d.FileName = $"{d.Id}-{safe}";
        if (read.Photos is { } ph) await WritePhotosAsync(dir, d.Id, ph, 0, ct);   // web copy + thumbnail per photo, served by /api/setdata/{id}/photo/{n}
        if (read.Slices is { } sl) for (int i = 0; i < sl.Count; i++) await File.WriteAllBytesAsync(Path.Combine(dir, $"{d.Id}-slice-{i}{sl[i].Ext}"), sl[i].Bytes, ct);
        if (read.Shells is { } sh) for (int i = 0; i < sh.Count; i++) await File.WriteAllBytesAsync(Path.Combine(dir, $"{d.Id}-shell-{i}.bin"), sh[i], ct);
        if (read.Image is { } im) await File.WriteAllBytesAsync(Path.Combine(dir, $"{d.Id}-image{im.Ext}"), im.Bytes, ct);   // a survey picture, served by /api/setdata/{id}/image
        File.Move(tmp, Path.Combine(dir, d.FileName), true);
        await db.SaveChangesAsync(ct);
        return d;
    }
}
