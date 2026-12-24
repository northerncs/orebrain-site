using System.Globalization;
using System.IO.Compression;
using System.Text.Json.Nodes;
using NetTopologySuite.Geometries;

namespace OreBrain.Services;

/// <summary>3D models (import plan stage D, 2026-12-23): closed shells such as a magnetic inversion's isosurfaces (MVI amplitude >= 0.01 SI ...) or an orebody wireframe.
/// Upload kind "model" = a .zip of shells, either
/// <list type="bullet">
/// <item>Wavefront .obj files with vertices in UTM NAD83 (easting, northing, elevation in m above sea level), one shell per file; or</item>
/// <item>kirklandgold.com's own shell format (an index.json with "format": "kg-bin", "origin": [E0, N0] and a list of {k, name, col, comp, level};
///   each k.bin = uint32 vertex count, uint32 triangle count, int16 x/y/z in decimetres with x = E - E0, y = elevation, z = -(N - N0), padding to 4, uint16 indices).</item>
/// </list>
/// An optional index.json names each shell (file or k), its colour, its group (e.g. "Amplitude") and its level. Each shell becomes one feature (its footprint box, Props:
/// name, colour, group, level, shell number) and one file {id}-shell-{n}.bin in the set's folder, served by /api/setdata/{id}/shell/{n} through the same check:
/// int32 zone, uint32 vertices, uint32 triangles, int32 0, float64 E0, float64 N0, then float32 (E - E0, N - N0, elevation) per vertex, then uint32 indices.
/// The 3D view draws them (ob-setdata.js); /map doesn't.</summary>
public static partial class SetData
{
    const int MaxShells = 200, MaxShellVerts = 2_000_000;

    sealed record Shell(string Name, string? Colour, string? Group, double? Level, double[] E, double[] N, double[] Z, int[] Tri);

    static Read ReadModel(string zipPath, int zone)
    {
        using var z = ZipFile.OpenRead(zipPath);
        var idxEntry = z.Entries.FirstOrDefault(e => e.Name.Equals("index.json", StringComparison.OrdinalIgnoreCase));
        JsonNode? idx = null;
        if (idxEntry is not null) using (var s = new StreamReader(idxEntry.Open())) idx = JsonNode.Parse(s.ReadToEnd());
        var list = (idx as JsonArray) ?? idx?["shells"] as JsonArray ?? [];
        JsonObject? Meta(string key) => list.OfType<JsonObject>().FirstOrDefault(o => string.Equals((string?)o["k"] ?? Path.GetFileNameWithoutExtension((string?)o["file"] ?? ""), key, StringComparison.OrdinalIgnoreCase));
        if (idx?["zone"] is { } zz && (int)zz is >= 14 and <= 18) zone = (int)zz;
        var shells = new List<Shell>();
        if ((string?)idx?["format"] == "kg-bin")
        {
            var o = idx!["origin"] as JsonArray ?? throw new InvalidDataException("index.json needs \"origin\": [E0, N0] for the kg-bin format.");
            double e0 = (double)o[0]!, n0 = (double)o[1]!;
            foreach (var m in list.OfType<JsonObject>())
            {
                var k = (string?)m["k"] ?? throw new InvalidDataException("Each shell in index.json needs \"k\".");
                var en = z.Entries.FirstOrDefault(e => e.Name.Equals(k + ".bin", StringComparison.OrdinalIgnoreCase)) ?? throw new InvalidDataException($"{k}.bin is missing from the zip.");
                byte[] b; using (var ms = new MemoryStream()) { using var s = en.Open(); s.CopyTo(ms); b = ms.ToArray(); }
                int nv = (int)BitConverter.ToUInt32(b, 0), nt = (int)BitConverter.ToUInt32(b, 4);
                if (nv > 65535 || 8 + nv * 6 > b.Length) throw new InvalidDataException($"{k}.bin isn't a kg-bin shell.");
                var off = 8 + nv * 6 + (nv * 6) % 4;
                if (off + nt * 6 > b.Length) throw new InvalidDataException($"{k}.bin is cut short.");
                var E = new double[nv]; var N = new double[nv]; var Z = new double[nv];
                for (int i = 0; i < nv; i++)
                {
                    E[i] = e0 + BitConverter.ToInt16(b, 8 + i * 6) / 10.0;
                    Z[i] = BitConverter.ToInt16(b, 10 + i * 6) / 10.0;
                    N[i] = n0 - BitConverter.ToInt16(b, 12 + i * 6) / 10.0;
                }
                var T = new int[nt * 3]; for (int i = 0; i < T.Length; i++) T[i] = BitConverter.ToUInt16(b, off + i * 2);
                shells.Add(new((string?)m["name"] ?? k, (string?)m["col"] ?? (string?)m["colour"], (string?)m["comp"] ?? (string?)m["group"], (double?)m["level"], E, N, Z, T));
            }
        }
        else
            foreach (var en in z.Entries.Where(e => e.Name.EndsWith(".obj", StringComparison.OrdinalIgnoreCase)).OrderBy(e => e.Name))
            {
                using var rd = new StreamReader(en.Open());
                var E = new List<double>(); var N = new List<double>(); var Z = new List<double>(); var T = new List<int>();
                string? line;
                while ((line = rd.ReadLine()) is not null)
                {
                    var f = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                    if (f.Length >= 4 && f[0] == "v")
                    {
                        E.Add(double.Parse(f[1], CultureInfo.InvariantCulture)); N.Add(double.Parse(f[2], CultureInfo.InvariantCulture)); Z.Add(double.Parse(f[3], CultureInfo.InvariantCulture));
                        if (E.Count > MaxShellVerts) throw new InvalidDataException($"{en.Name} has over {MaxShellVerts:N0} vertices: simplify it first.");
                    }
                    else if (f.Length >= 4 && f[0] == "f")
                    {
                        var ix = f.Skip(1).Select(t => int.Parse(t.Split('/')[0], CultureInfo.InvariantCulture)).Select(i => i < 0 ? E.Count + i : i - 1).ToArray();
                        for (int i = 1; i + 1 < ix.Length; i++) { T.Add(ix[0]); T.Add(ix[i]); T.Add(ix[i + 1]); }   // fans for quads and polygons
                    }
                }
                if (E.Count == 0 || T.Count == 0) continue;
                if (E.Any(x => x is < 160_000 or > 840_000) || N.Any(y => y is < 4_600_000 or > 6_300_000))
                    throw new InvalidDataException($"{en.Name}: vertices must be UTM NAD83 easting, northing, elevation (a local or scaled model needs converting first).");
                if (T.Any(i => i < 0 || i >= E.Count)) throw new InvalidDataException($"{en.Name} has a face pointing at a vertex that isn't there.");
                var key = Path.GetFileNameWithoutExtension(en.Name); var m = Meta(key);
                shells.Add(new((string?)m?["name"] ?? key, (string?)m?["col"] ?? (string?)m?["colour"], (string?)m?["comp"] ?? (string?)m?["group"], (double?)m?["level"], E.ToArray(), N.ToArray(), Z.ToArray(), T.ToArray()));
            }
        // depth slices: flat pictures at an elevation (an IP model's chargeability at 300 m above sea level ...): index.json "slices": [{image, bounds: [w, s, e, n] lon/lat, elev, name, group}]
        var slices = new List<(byte[] Bytes, string Ext, JsonObject Meta, Geometry Box)>();
        foreach (var m in (idx?["slices"] as JsonArray ?? []).OfType<JsonObject>())
        {
            var im = (string?)m["image"] ?? throw new InvalidDataException("Each slice needs \"image\".");
            var en = z.Entries.FirstOrDefault(e => e.FullName.Equals(im, StringComparison.OrdinalIgnoreCase) || e.Name.Equals(Path.GetFileName(im), StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidDataException($"{im} is missing from the zip.");
            if (m["bounds"] is not JsonArray b || b.Count != 4) throw new InvalidDataException($"Slice {im} needs \"bounds\": [west, south, east, north] in longitude / latitude.");
            double w = (double)b[0]!, s = (double)b[1]!, ea = (double)b[2]!, no = (double)b[3]!;
            if (w > ea) (w, ea) = (ea, w); if (s > no) (s, no) = (no, s);
            if (w > 0 || ea - w > 1 || no - s > 1) throw new InvalidDataException($"Slice {im}: bounds must be longitude / latitude, under a degree across.");
            if (m["elev"] is null) throw new InvalidDataException($"Slice {im} needs \"elev\" (m above sea level).");
            byte[] bytes; using (var ms = new MemoryStream()) { using var st = en.Open(); st.CopyTo(ms); bytes = ms.ToArray(); }
            if (bytes.Length > 20_000_000) throw new InvalidDataException($"Slice {im} is over 20 MB.");
            slices.Add((bytes, Path.GetExtension(en.Name).ToLowerInvariant(), m, Gf.CreatePolygon([new(w, s), new(ea, s), new(ea, no), new(w, no), new(w, s)])));
        }
        if (shells.Count == 0 && slices.Count == 0) throw new InvalidDataException("No shells or slices in the zip: .obj files in UTM, kirklandgold.com's index.json + .bin files, or index.json \"slices\".");
        if (shells.Count > MaxShells) throw new InvalidDataException($"Over {MaxShells} shells: split the model.");
        var feats = new List<(Geometry, string?, string?)>(); var blobs = new List<byte[]>();   // shells first (feature n = shell n), then slices
        double zLo = double.MaxValue, zHi = double.MinValue;
        for (int n = 0; n < shells.Count; n++)
        {
            var s = shells[n];
            double e0 = Math.Floor(s.E.Min()), n0 = Math.Floor(s.N.Min());
            using var ms = new MemoryStream(); using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, true))
            {
                w.Write(zone); w.Write((uint)s.E.Length); w.Write((uint)(s.Tri.Length / 3)); w.Write(0); w.Write(e0); w.Write(n0);
                for (int i = 0; i < s.E.Length; i++) { w.Write((float)(s.E[i] - e0)); w.Write((float)(s.N[i] - n0)); w.Write((float)s.Z[i]); }
                foreach (var t in s.Tri) w.Write((uint)t);
            }
            blobs.Add(ms.ToArray());
            zLo = Math.Min(zLo, s.Z.Min()); zHi = Math.Max(zHi, s.Z.Max());
            var (la0, lo0) = Utm.To(s.E.Min(), s.N.Min(), zone); var (la1, lo1) = Utm.To(s.E.Max(), s.N.Max(), zone);
            var box = Gf.CreatePolygon([new(lo0, la0), new(lo1, la0), new(lo1, la1), new(lo0, la1), new(lo0, la0)]);
            var p = new JsonObject { ["shell"] = n, ["colour"] = s.Colour, ["group"] = s.Group, ["level"] = s.Level, ["verts"] = s.E.Length, ["tris"] = s.Tri.Length / 3,
                ["top"] = Math.Round(s.Z.Max(), 1), ["bottom"] = Math.Round(s.Z.Min(), 1) };
            feats.Add((box, s.Name, p.ToJsonString()));
        }
        var slBlobs = new List<(byte[], string)>();
        for (int n = 0; n < slices.Count; n++)
        {
            var (bytes, ext, m, box) = slices[n]; var el = (double)m["elev"]!;
            slBlobs.Add((bytes, ext));
            var p = new JsonObject { ["slice"] = n, ["ext"] = ext, ["elev"] = el, ["group"] = (string?)m["group"], ["level"] = el, ["top"] = el, ["bottom"] = el, ["unit"] = (string?)m["unit"] };
            foreach (var k in new[] { "legend", "scale" }) if (m[k] is { } v) p[k] = v.DeepClone();
            feats.Add((box, (string?)m["name"] ?? $"{el:0} m above sea level", p.ToJsonString()));
            zLo = Math.Min(zLo, el); zHi = Math.Max(zHi, el);
        }
        var groups = shells.Select(s => s.Group ?? "").Concat(slices.Select(s => (string?)s.Meta["group"] ?? "")).Distinct().Count();
        return new Read(feats, $"3D model, {shells.Count} shells and {slices.Count} slices in {groups} group{(groups == 1 ? "" : "s")}, {zLo:0} to {zHi:0} m above sea level, UTM zone {zone}")
            { Shells = blobs, Slices = slBlobs };
    }
}
