using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using NetTopologySuite.Geometries;

namespace OreBrain.Services;

/// <summary>The richer upload kinds of a set's own data (2026-12-23, first tried on Kirkland Gold's own record; any client's files read the same way):
/// <list type="bullet">
/// <item><b>Drill holes</b> (kind holes / planned): a .zip of CSV files - collars (required), surveys, assays, intervals - matched by hole id.
///   Each hole becomes one feature: its trace on the surface (or the collar point if vertical) with the desurveyed path (minimum curvature),
///   its assays and its logged intervals in Props, so /map and the 3D view need no other table.</item>
/// <item><b>Survey picture</b> (kind picture): a .zip with one image (.png/.jpg/.webp, north up, in longitude / latitude) and a .json giving its bounds.</item>
/// <item>CSV points keep their other columns (a sample's Au, type, year) in Props.</item>
/// </list>
/// Column names are matched loosely (hole / hole_id / holeid, from / from_m, azimuth / az ...). Coordinates: UTM NAD83 or lon/lat, as the other uploads.</summary>
public static partial class SetData
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    static bool HasCsv(string zipPath, string word)
    {
        try { using var z = ZipFile.OpenRead(zipPath); return z.Entries.Any(e => IsCsv(e.Name) && e.Name.Contains(word, StringComparison.OrdinalIgnoreCase)); }
        catch (InvalidDataException) { return false; }
    }
    static bool IsCsv(string n) => n.EndsWith(".csv", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".txt", StringComparison.OrdinalIgnoreCase);

    // ---- a small CSV table: header row, quoted fields, comma / tab / semicolon
    sealed class Table
    {
        public List<string> Head = [];
        public List<string[]> Rows = [];
        public int Col(params string[] names) { foreach (var n in names) { var i = Head.IndexOf(n); if (i >= 0) return i; } return -1; }
        public string? S(string[] r, int i) => i >= 0 && i < r.Length && r[i].Length > 0 ? r[i] : null;
        public double? D(string[] r, int i) => S(r, i) is { } v && double.TryParse(v, NumberStyles.Float, Inv, out var d) ? d : null;
    }
    static Table ReadTable(TextReader rd)
    {
        var t = new Table(); string? line; char sep = ','; bool first = true;
        while ((line = rd.ReadLine()) is not null)
        {
            if (line.Trim().Length == 0) continue;
            if (first) { sep = line.Contains('\t') ? '\t' : line.Contains(';') && !line.Contains(',') ? ';' : ','; }
            var f = Split(line, sep);
            if (first) { t.Head = f.Select(h => h.Trim().ToLowerInvariant().Replace(' ', '_')).ToList(); first = false; }
            else t.Rows.Add(f.Select(v => v.Trim()).ToArray());
        }
        return t;
    }
    static List<string> Split(string line, char sep)
    {
        var o = new List<string>(); var sb = new System.Text.StringBuilder(); bool q = false;
        for (int i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (c == '"') { if (q && i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; } else q = !q; }
            else if (c == sep && !q) { o.Add(sb.ToString()); sb.Clear(); }
            else sb.Append(c);
        }
        o.Add(sb.ToString()); return o;
    }
    static Table? Entry(ZipArchive z, string word)
    {
        var e = z.Entries.FirstOrDefault(x => IsCsv(x.Name) && x.Name.Contains(word, StringComparison.OrdinalIgnoreCase));
        if (e is null) return null;
        using var s = new StreamReader(e.Open()); return ReadTable(s);
    }

    /// <summary>A CSV point's other columns as JSON (numbers stay numbers); null when there are none.</summary>
    static string? RowProps(List<string> head, string[] r, params int[] skip)
    {
        var o = new JsonObject();
        for (int i = 0; i < head.Count && i < r.Length; i++)
        {
            if (skip.Contains(i) || r[i].Length == 0 || head[i].Length == 0) continue;
            o[head[i]] = double.TryParse(r[i], NumberStyles.Float, Inv, out var d) && !r[i].StartsWith('0') || r[i] == "0" || r[i].StartsWith("0.") ? JsonValue.Create(d) : JsonValue.Create(r[i]);
        }
        return o.Count == 0 ? null : o.ToJsonString();
    }

    static readonly string[] HoleKeys = ["hole", "hole_id", "holeid", "hole_name", "bhid", "dhid", "name", "id"];

    // ---- drill holes
    static Read ReadHoles(string zipPath, int zone)
    {
        using var z = ZipFile.OpenRead(zipPath);
        var col = Entry(z, "collar") ?? throw new InvalidDataException("No collars CSV in the zip (a file whose name has \"collar\" in it).");
        var sur = Entry(z, "survey"); var asy = Entry(z, "assay"); var itv = Entry(z, "interval") ?? Entry(z, "lith") ?? Entry(z, "log");

        int ch = col.Col(HoleKeys), cx = col.Col("x", "east", "easting", "e", "collar_e", "lon", "long", "longitude"), cy = col.Col("y", "north", "northing", "n", "collar_n", "lat", "latitude");
        if (ch < 0 || cx < 0 || cy < 0) throw new InvalidDataException("The collars CSV needs hole, x / easting / longitude and y / northing / latitude columns.");
        int cz = col.Col("z", "elev", "elevation", "rl", "collar_elev", "elevation_m"), cl = col.Col("length", "length_m", "depth", "eoh", "total_depth", "max_depth"),
            cn = col.Col("hole_name", "name", "label"), ca = col.Col("azimuth", "az", "azi", "bearing"), cd = col.Col("dip", "inclination", "incl"), cyr = col.Col("year", "year_drilled", "date"), cco = col.Col("company", "operator", "drilled_by");

        // surveys and assays by hole
        var surveys = new Dictionary<string, List<(double At, double Az, double Dip)>>(StringComparer.OrdinalIgnoreCase);
        if (sur is not null)
        {
            int sh = sur.Col(HoleKeys), sa = sur.Col("depth", "depth_m", "at", "distance", "from"), saz = sur.Col("azimuth", "az", "azi"), sd = sur.Col("dip", "inclination", "incl");
            if (sh >= 0 && sa >= 0 && saz >= 0 && sd >= 0)
                foreach (var r in sur.Rows)
                    if (sur.S(r, sh) is { } h && sur.D(r, sa) is { } at && sur.D(r, saz) is { } az && sur.D(r, sd) is { } dp)
                        (surveys.TryGetValue(h, out var l) ? l : surveys[h] = []).Add((at, az, dp));
        }
        var assays = new Dictionary<string, JsonArray>(StringComparer.OrdinalIgnoreCase); int nAssay = 0;
        if (asy is not null)
        {
            int ah = asy.Col(HoleKeys), af = asy.Col("from", "from_m", "depth_from"), at = asy.Col("to", "to_m", "depth_to"), ael = asy.Col("element", "analyte"), av = asy.Col("value", "result"),
                au = asy.Col("unit", "units"), asmp = asy.Col("sample", "sample_id", "sample_no", "sampleid");
            if (ah < 0 || af < 0 || at < 0) throw new InvalidDataException("The assays CSV needs hole, from and to columns.");
            // long format (element, value, unit per row) or wide (one column per element, e.g. au_ppb, cu_ppm, au_gpt)
            var wide = ael < 0 ? asy.Head.Select((h, i) => (h, i)).Where(c => c.i != ah && c.i != af && c.i != at && c.i != asmp && ElemOf(c.h) is not null).ToList() : [];
            foreach (var r in asy.Rows)
            {
                if (asy.S(r, ah) is not { } h || asy.D(r, af) is not { } f || asy.D(r, at) is not { } t) continue;
                var list = assays.TryGetValue(h, out var l) ? l : assays[h] = [];
                void One(string el, string? v, string? unit)
                {
                    if (v is null) return;
                    double? val = double.TryParse(v.TrimStart('<', '>', ' '), NumberStyles.Float, Inv, out var d) ? d * (v.StartsWith('<') ? .5 : 1)   // "<5" = below detection: half
                        : System.Text.RegularExpressions.Regex.IsMatch(v, @"^\s*(nil|trace|tr|nd|bdl)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase) ? 0 : null;   // nil / trace = 0
                    if (val is null) return;
                    list.Add(new JsonArray(Math.Round(f, 2), Math.Round(t, 2), el, val, unit, asy.S(r, asmp))); nAssay++;
                }
                if (ael >= 0) One(asy.S(r, ael) ?? "?", asy.S(r, av), asy.S(r, au));
                else foreach (var (hd, i) in wide) { var (el, unit) = ElemOf(hd)!.Value; One(el, asy.S(r, i), unit); }
            }
        }
        var logs = new Dictionary<string, JsonArray>(StringComparer.OrdinalIgnoreCase);
        if (itv is not null)
        {
            int ih = itv.Col(HoleKeys), ifr = itv.Col("from", "from_m"), ito = itv.Col("to", "to_m"), inm = itv.Col("code", "lith", "rock", "unit", "interval_type", "type"), ids = itv.Col("description", "desc", "comment", "notes", "name");
            if (ih >= 0 && ifr >= 0 && ito >= 0)
                foreach (var r in itv.Rows)
                    if (itv.S(r, ih) is { } h && itv.D(r, ifr) is { } f && itv.D(r, ito) is { } t)
                        (logs.TryGetValue(h, out var l) ? l : logs[h] = []).Add(new JsonArray(f, t, itv.S(r, inm), Trunc(itv.S(r, ids), 300)));
        }

        // coordinates: lon/lat by the numbers, else UTM (zone from the form)
        var rows = col.Rows.Where(r => col.D(r, cx) is not null && col.D(r, cy) is not null).ToList();
        bool lonlat = rows.All(r => Math.Abs(col.D(r, cx)!.Value) <= 180 && Math.Abs(col.D(r, cy)!.Value) <= 90);
        if (!lonlat && (zone is < 14 or > 18)) throw new InvalidDataException("Pick the UTM zone (Ontario is 15, 16, 17 or 18).");
        var feats = new List<(Geometry, string?, string?)>(); int nPath = 0;
        var skip = new[] { ch, cn, cx, cy, cz, cl, ca, cd, cyr, cco };
        foreach (var r in rows)
        {
            var id = col.S(r, ch); if (id is null) continue;
            double x = col.D(r, cx)!.Value, y = col.D(r, cy)!.Value, lat, lon;
            if (lonlat) { lon = x; lat = y; }
            else
            {
                if (x is < 150_000 or > 850_000 || y is < 4_600_000 or > 6_800_000) throw new InvalidDataException($"Hole {id}: {x}, {y} is neither longitude / latitude nor UTM in Ontario.");
                (lat, lon) = Utm.To(x, y, zone);
            }
            double? len = col.D(r, cl), az = col.D(r, ca), dip = col.D(r, cd);
            var st = surveys.TryGetValue(id, out var sv) ? sv.OrderBy(s => s.At).ToList() : [];
            var path = Desurvey(len, az, dip, st);
            var shownName = cn >= 0 && cn != ch && col.S(r, cn) is { } nm ? nm : id;   // a "name" column beside the id: the name people know the hole by
            var p = new JsonObject { ["hole"] = shownName };
            if (shownName != id) p["id"] = id;
            if (col.S(r, cyr) is { } yr) p["year"] = yr.Length >= 4 && int.TryParse(yr[..4], out var yy) ? yy : yr;
            if (col.S(r, cco) is { } co && PublicGeo.Firms(co) is { } firm) p["company"] = firm;   // the company part only, never a person (as every public layer)
            if (len is not null) p["length"] = len; if (az is not null) p["az"] = az; if (dip is not null) p["dip"] = dip; if (col.D(r, cz) is { } el) p["elev"] = el;
            if (st.Count > 0) p["surveys"] = st.Count;
            if (path.Count > 1) { p["path"] = new JsonArray(path.Select(q => (JsonNode)new JsonArray(q.D, q.E, q.N, q.Down)).ToArray()); nPath++; }
            if (assays.TryGetValue(id, out var aa)) p["assays"] = aa;
            if (logs.TryGetValue(id, out var lg)) p["logs"] = lg;
            for (int i = 0; i < col.Head.Count && i < r.Length; i++)
                if (!skip.Contains(i) && r[i].Length > 0 && !p.ContainsKey(col.Head[i])) p[col.Head[i]] = Trunc(r[i], 300);
            // on the map: the trace as seen from above, else the collar
            double kx = 111_320 * Math.Cos(lat * Math.PI / 180), ky = 110_540;
            Geometry g = path.Count > 1 && Math.Abs(path[^1].E) + Math.Abs(path[^1].N) > 1
                ? Gf.CreateLineString(path.Select(q => new Coordinate(lon + q.E / kx, lat + q.N / ky)).ToArray())
                : Gf.CreatePoint(new Coordinate(lon, lat));
            feats.Add((Fix(g)!, shownName, p.ToJsonString()));
        }
        if (feats.Count == 0) throw new InvalidDataException("No collars with coordinates in the collars CSV.");
        var unmatched = assays.Keys.Count(k => !rows.Any(r => string.Equals(col.S(r, ch), k, StringComparison.OrdinalIgnoreCase)));
        return new Read(feats, $"drill holes, {(lonlat ? "longitude / latitude" : $"UTM zone {zone} NAD83 (zone from the form)")}: {feats.Count:N0} holes, {nPath:N0} with a path" +
            $"{(surveys.Count > 0 ? $", {surveys.Count:N0} with surveys" : "")}{(nAssay > 0 ? $", {nAssay:N0} assay values" : "")}{(logs.Count > 0 ? $", {logs.Values.Sum(v => v.Count):N0} logged intervals" : "")}" +
            $"{(unmatched > 0 ? $"; {unmatched} assay holes had no collar" : "")}");
    }
    static string? Trunc(string? s, int n) => s is null ? null : s.Length <= n ? s : s[..n];

    /// <summary>A wide assay column's element and unit: "au_ppb" → (Au, ppb), "cu_pct" → (Cu, %), "au" → (Au, null). Null when it isn't one.</summary>
    static (string El, string? Unit)? ElemOf(string h)
    {
        var m = System.Text.RegularExpressions.Regex.Match(h, @"^([a-z]{1,2})(?:[_\s(]+(ppb|ppm|pct|%|g/?t|gpt|oz/?t|opt)\)?)?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (!m.Success || !Elements.Contains(m.Groups[1].Value.ToLowerInvariant())) return null;
        var el = char.ToUpper(m.Groups[1].Value[0]) + m.Groups[1].Value[1..].ToLowerInvariant();
        var u = m.Groups[2].Value.ToLowerInvariant() switch { "" => null, "pct" => "%", "gpt" or "gt" => "g/t", "opt" or "ozt" => "oz/t", var x => x };
        return (el, u);
    }
    static readonly HashSet<string> Elements = ["au", "ag", "cu", "zn", "pb", "ni", "co", "mo", "as", "sb", "bi", "te", "w", "pt", "pd", "fe", "s", "u", "li", "cr", "mn", "ba", "hg", "sn", "zr", "v"];

    /// <summary>Hole path by minimum curvature: stations (depth, east m, north m, metres down) from the collar. Dip may be given negative or positive down.
    /// No length = no path; no surveys = straight at the collar's azimuth and dip; past the last survey it goes on straight.</summary>
    internal static List<(double D, double E, double N, double Down)> Desurvey(double? length, double? az, double? dip, List<(double At, double Az, double Dip)> surveys)
    {
        var st = new List<(double At, double Az, double Dip)>();
        if (az is not null && dip is not null) st.Add((0, az.Value, dip.Value));
        foreach (var s in surveys) if (st.Count == 0 || s.At > st[^1].At + .01) st.Add(s); else if (s.At <= .01 && st.Count == 1) st[0] = s;
        var len = length ?? (st.Count > 0 ? st[^1].At : 0);
        if (st.Count == 0 || len <= 0) return [];
        if (st[0].At > .01) st.Insert(0, (0, st[0].Az, st[0].Dip));
        if (st[^1].At < len - .01) st.Add((len, st[^1].Az, st[^1].Dip));
        static (double, double, double) V(double az, double dip)
        {
            double a = az * Math.PI / 180, d = Math.Abs(dip) * Math.PI / 180;   // dip = degrees below horizontal
            return (Math.Sin(a) * Math.Cos(d), Math.Cos(a) * Math.Cos(d), Math.Sin(d));   // east, north, down
        }
        var o = new List<(double, double, double, double)> { (0, 0, 0, 0) };
        double e = 0, n = 0, dn = 0;
        for (int i = 1; i < st.Count && st[i - 1].At < len; i++)
        {
            var (e1, n1, d1) = V(st[i - 1].Az, st[i - 1].Dip); var (e2, n2, d2) = V(st[i].Az, st[i].Dip);
            var L = Math.Min(st[i].At, len) - st[i - 1].At; if (L <= 0) continue;
            var cos = Math.Clamp(e1 * e2 + n1 * n2 + d1 * d2, -1, 1); var b = Math.Acos(cos); var rf = b < 1e-6 ? 1 : 2 / b * Math.Tan(b / 2);
            e += L / 2 * (e1 + e2) * rf; n += L / 2 * (n1 + n2) * rf; dn += L / 2 * (d1 + d2) * rf;
            o.Add((Math.Round(Math.Min(st[i].At, len), 1), Math.Round(e, 1), Math.Round(n, 1), Math.Round(dn, 1)));
        }
        return o;
    }

    // ---- survey picture: one image + a .json with its bounds, in longitude / latitude
    static Read ReadPicture(string zipPath, int zone)
    {
        using var z = ZipFile.OpenRead(zipPath);
        var img = z.Entries.FirstOrDefault(e => System.Text.RegularExpressions.Regex.IsMatch(e.Name, @"\.(png|jpe?g|webp)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            ?? throw new InvalidDataException("No .png, .jpg or .webp image in the zip.");
        var js = z.Entries.FirstOrDefault(e => e.Name.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidDataException("No .json in the zip giving the image's bounds: {\"bounds\": [west, south, east, north]} in longitude / latitude.");
        JsonNode? j; using (var s = new StreamReader(js.Open())) j = JsonNode.Parse(s.ReadToEnd());
        double w, so, ea, no;
        if (j?["bounds"] is JsonArray b && b.Count == 4) { w = (double)b[0]!; so = (double)b[1]!; ea = (double)b[2]!; no = (double)b[3]!; }
        else if (j?["bounds_ll"] is JsonArray bl && bl.Count == 2) { so = (double)bl[0]![0]!; w = (double)bl[0]![1]!; no = (double)bl[1]![0]!; ea = (double)bl[1]![1]!; }   // Leaflet's [[s, w], [n, e]]
        else throw new InvalidDataException("The .json needs \"bounds\": [west, south, east, north] (longitude / latitude) or \"bounds_ll\": [[south, west], [north, east]].");
        if (w > ea) (w, ea) = (ea, w); if (so > no) (so, no) = (no, so);
        if (w < -180 || ea > 180 || so < -90 || no > 90 || w > 0 && so < 0) throw new InvalidDataException("The bounds must be longitude / latitude (Ontario's longitudes are negative).");
        if ((ea - w) > 1 || (no - so) > 1) throw new InvalidDataException("The picture covers more than a degree: a property survey should be smaller.");
        byte[] bytes; using (var ms = new MemoryStream()) { using var s = img.Open(); s.CopyTo(ms); bytes = ms.ToArray(); }
        if (bytes.Length > 20_000_000) throw new InvalidDataException("The image is over 20 MB: save it smaller (2,000-4,000 pixels a side is plenty).");
        var p = new JsonObject { ["image"] = img.Name };
        foreach (var k in new[] { "title", "unit", "method", "source", "coords", "legend", "scale" }) if (j?[k] is { } v) p[k] = v.DeepClone();
        var shape = Gf.CreatePolygon([new(w, so), new(ea, so), new(ea, no), new(w, no), new(w, so)]);
        return new Read([(shape, (string?)j?["title"]?.ToString() ?? Path.GetFileNameWithoutExtension(img.Name), p.ToJsonString())],
            $"survey picture {img.Name}, {bytes.Length / 1024:N0} KB, longitude / latitude bounds", (bytes, Path.GetExtension(img.Name).ToLowerInvariant()));
    }
}
