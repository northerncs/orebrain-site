using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using NetTopologySuite.Geometries;
using Point = NetTopologySuite.Geometries.Point;

namespace OreBrain.Services;

/// <summary>Photos and core photos for a set's own data (2026-12-23, after the Kirkland Gold import): a .zip of pictures plus one CSV saying where each was taken.
/// Each picture is saved twice, a web copy (1600 px on the long side) and a thumbnail (320 px), as `{id}-photo-{n}-w.jpg` / `-t.jpg`, served by
/// /api/setdata/{id}/photo/{n}?s=t|w through the set's access check. More photos can be added to the same dataset later (AddPhotosAsync), so a big set
/// goes in as several uploads under the 60 MB limit. System.Drawing (GDI+): Windows only, which this site is (IIS).</summary>
public static partial class SetData
{
    public const int MaxPhotos = 1500;

    static bool IsPicture(string n) => System.Text.RegularExpressions.Regex.IsMatch(n, @"\.(jpe?g|png|webp|gif|bmp|tiff?)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>first = the number the first new photo gets (0 for a new dataset; the next free number when adding).</summary>
    static Read ReadPhotos(string zipPath, int zone, int first = 0)
    {
        using var z = ZipFile.OpenRead(zipPath);
        var pics = z.Entries.Where(e => IsPicture(e.Name) && !e.FullName.StartsWith("__MACOSX")).ToList();
        if (pics.Count == 0) throw new InvalidDataException("No pictures (.jpg, .png ...) in the zip.");
        var csvE = z.Entries.FirstOrDefault(e => IsCsv(e.Name)) ?? throw new InvalidDataException("The zip needs a CSV (e.g. photos.csv) with a file column and where each photo was taken (x / y or longitude / latitude).");
        Table t; using (var r = new StreamReader(csvE.Open())) t = ReadTable(r);
        int cf = t.Col("file", "filename", "file_name", "photo", "image", "picture"), cx = t.Col("x", "easting", "east", "e", "lon", "long", "longitude"), cy = t.Col("y", "northing", "north", "n", "lat", "latitude");
        if (cf < 0 || cx < 0 || cy < 0) throw new InvalidDataException("The photos CSV needs file, x (easting / longitude) and y (northing / latitude) columns.");
        int ccap = t.Col("caption", "name", "title", "description", "label"), ctk = t.Col("taken", "date", "taken_date"), ch = t.Col(HoleKeys.Where(k => k is not "name" and not "id").ToArray()),
            cfr = t.Col("from", "from_m", "depth_from"), cto = t.Col("to", "to_m", "depth_to");
        var byName = pics.GroupBy(e => e.Name.ToLowerInvariant()).ToDictionary(g => g.Key, g => g.First());
        var rows = t.Rows.Where(r => t.S(r, cf) is not null).ToList();
        if (rows.Count > MaxPhotos) throw new InvalidDataException($"{rows.Count:N0} photos: more than the {MaxPhotos:N0} one upload may hold.");

        // positions: lon/lat or UTM, decided on the numbers as for any CSV
        var pos = rows.Select(r => (r, X: t.D(r, cx), Y: t.D(r, cy))).Where(p => p.X is not null && p.Y is not null).ToList();
        if (pos.Count == 0) throw new InvalidDataException("No photo has a position (x and y).");
        bool lonlat = pos.All(p => Math.Abs(p.X!.Value) <= 180 && Math.Abs(p.Y!.Value) <= 90);
        if (!lonlat && pos.Any(p => p.X is < 150_000 or > 850_000 || p.Y is < 4_600_000 or > 6_800_000))
            throw new InvalidDataException("The photo positions are neither longitude / latitude nor UTM in Ontario.");
        if (lonlat && pos.Any(p => p.X > 0)) throw new InvalidDataException("Longitudes must be negative in Ontario (are latitude and longitude swapped?).");

        var feats = new List<(Geometry, string?, string?)>(); var photos = new List<(byte[] Web, byte[] Thumb)>(); var missing = new List<string>(); int unreadable = 0;
        foreach (var (r, x, y) in pos)
        {
            var fn = Path.GetFileName(t.S(r, cf)!.Replace('\\', '/')).ToLowerInvariant();
            if (!byName.TryGetValue(fn, out var e)) { missing.Add(t.S(r, cf)!); continue; }
            byte[] src; using (var ms = new MemoryStream()) { using var s = e.Open(); s.CopyTo(ms); src = ms.ToArray(); }
            (byte[], byte[]) pair;
            try { pair = (Shrink(src, 1600, 82), Shrink(src, 320, 75)); } catch (Exception ex) when (ex is ArgumentException or ExternalException or OutOfMemoryException) { unreadable++; continue; }
            double lon = x!.Value, lat = y!.Value; if (!lonlat) (lat, lon) = Utm.To(x.Value, y.Value, zone);
            var p = RowProps(t.Head, r, cf, cx, cy) is { } js ? (JsonObject)JsonNode.Parse(js)! : new JsonObject();
            p["photo"] = first + photos.Count; p["file"] = e.Name;
            photos.Add(pair);
            feats.Add((new Point(lon, lat) { SRID = 4326 }, t.S(r, ccap) ?? Path.GetFileNameWithoutExtension(e.Name), p.ToJsonString()));
        }
        if (feats.Count == 0) throw new InvalidDataException(missing.Count > 0 ? $"None of the CSV's files are in the zip (first: {missing[0]})." : "No photo could be read.");
        var unlisted = pics.Count - feats.Count - unreadable;
        var holes = feats.Count(f => f.Item3 is { } s && s.Contains("\"hole"));
        return new Read(feats, $"photos, {(lonlat ? "longitude / latitude" : $"UTM zone {zone} NAD83 (zone from the form)")}: {feats.Count:N0} photos" +
            (holes > 0 ? $", {holes:N0} on a drill hole" : "") + (missing.Count > 0 ? $"; {missing.Count:N0} listed but not in the zip" : "") +
            (unlisted > 0 ? $"; {unlisted:N0} pictures not in the CSV, left out" : "") + (unreadable > 0 ? $"; {unreadable:N0} couldn't be read" : "")) { Photos = photos };
    }

    /// <summary>A JPEG no bigger than max px on its long side (never enlarged), turned upright by its EXIF orientation, metadata (GPS, camera) dropped.</summary>
    static byte[] Shrink(byte[] src, int max, long quality)
    {
        using var inMs = new MemoryStream(src);
        using var img = Image.FromStream(inMs, true, true);
        if (img.PropertyIdList.Contains(0x0112))
        {
            var o = img.GetPropertyItem(0x0112)?.Value is { Length: > 0 } v ? v[0] : 1;
            var rf = o switch { 3 => RotateFlipType.Rotate180FlipNone, 6 => RotateFlipType.Rotate90FlipNone, 8 => RotateFlipType.Rotate270FlipNone, _ => RotateFlipType.RotateNoneFlipNone };
            if (rf != RotateFlipType.RotateNoneFlipNone) img.RotateFlip(rf);
        }
        double k = Math.Min(1, (double)max / Math.Max(img.Width, img.Height));
        int w = Math.Max(1, (int)Math.Round(img.Width * k)), h = Math.Max(1, (int)Math.Round(img.Height * k));
        using var bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.White); g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.SmoothingMode = SmoothingMode.HighQuality; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            using var ia = new ImageAttributes(); ia.SetWrapMode(WrapMode.TileFlipXY);
            g.DrawImage(img, new Rectangle(0, 0, w, h), 0, 0, img.Width, img.Height, GraphicsUnit.Pixel, ia);
        }
        var enc = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
        using var ep = new EncoderParameters(1); ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, quality);
        using var outMs = new MemoryStream(); bmp.Save(outMs, enc, ep); return outMs.ToArray();
    }

    static async Task WritePhotosAsync(string dir, int id, List<(byte[] Web, byte[] Thumb)> photos, int first, CancellationToken ct)
    {
        for (int i = 0; i < photos.Count; i++)
        {
            await File.WriteAllBytesAsync(Path.Combine(dir, $"{id}-photo-{first + i}-w.jpg"), photos[i].Web, ct);
            await File.WriteAllBytesAsync(Path.Combine(dir, $"{id}-photo-{first + i}-t.jpg"), photos[i].Thumb, ct);
        }
    }

    /// <summary>More photos into an existing photos dataset (same name, label, audience); the zip is kept beside the first as `{id}-add-{n}-name.zip`.</summary>
    public static async Task<Data.SetDataset> AddPhotosAsync(Data.AppDbContext db, IWebHostEnvironment env, int setId, int dsId, IFormFile file, int zone, CancellationToken ct)
    {
        var d = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.FirstOrDefaultAsync(db.SetDatasets, x => x.Id == dsId && x.SetId == setId, ct)
            ?? throw new InvalidDataException("That photos dataset isn't in this set.");
        if (d.Kind != "photos") throw new InvalidDataException("Photos can only be added to a photos dataset.");
        var dir = Folder(env, setId); Directory.CreateDirectory(dir);
        int first = Directory.GetFiles(dir, $"{d.Id}-photo-*-t.jpg").Select(f => int.TryParse(Path.GetFileName(f).Split('-')[2], out var n) ? n + 1 : 0).DefaultIfEmpty(0).Max();
        var safe = System.Text.RegularExpressions.Regex.Replace(Path.GetFileName(file.FileName), @"[^\w.\-]+", "_");
        var tmp = Path.Combine(dir, "upload-" + Guid.NewGuid().ToString("N") + ".zip");
        await using (var s = File.Create(tmp)) await file.CopyToAsync(s, ct);
        Read read;
        try { read = ReadPhotos(tmp, zone, first); }
        catch (InvalidDataException) { File.Delete(tmp); throw; }
        if (d.Count + read.Features.Count > MaxPhotos * 4) { File.Delete(tmp); throw new InvalidDataException("That would make the dataset too big: start a new one."); }
        foreach (var f in read.Features) db.SetFeatures.Add(new Data.SetFeature { DatasetId = d.Id, Shape = f.Shape, Name = f.Name, Props = f.Props });
        d.Count += read.Features.Count;
        foreach (var f in read.Features) { var c = f.Shape.Coordinate; d.W = Math.Min(d.W, c.X); d.E = Math.Max(d.E, c.X); d.S = Math.Min(d.S, c.Y); d.N = Math.Max(d.N, c.Y); }
        d.ReadNote = Trunc($"{d.Count:N0} photos in all; last added: {read.Note}", 400);
        await WritePhotosAsync(dir, d.Id, read.Photos!, first, ct);
        File.Move(tmp, Path.Combine(dir, $"{d.Id}-add-{first}-{safe}"), true);
        await db.SaveChangesAsync(ct);
        return d;
    }
}
