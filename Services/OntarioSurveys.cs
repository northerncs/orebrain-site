using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Simplify;
using OreBrain.Data;

namespace OreBrain.Services;

/// <summary>
/// Ontario surveys layer (2026-12-24, Graham: public filed work goes in the Ontario layers; clients keep adding their own data in their set).
/// Rows come from Tools/ReadReports/find_surveys.py + load_surveys.py (free text pass, no AI): table OntarioSurveys, one row per report and survey kind.
/// /api/surveys?bbox&amp;z&amp;kinds= = the reports' work areas (AssessmentFiles.Shape) that hold a survey of those kinds, zoom 9+.
/// /api/surveys/{techId} = the card: each survey with instruments, contractor, spacing, line-km, grid tie, reading / map pages, each with its page.
/// Drawn by wwwroot/assets/ob-surveys.js (/map, Surveys menu).
/// Step 2 (2026-12-25, "Start step 2"): magnetic readings read from the reports (Tools/ReadReports/map_readings.py = values posted on vector plan maps,
/// extract_readings.py = printed tables with UTM) are gridded here with the same code as a set's own readings (SetData.Grid) into
/// App_Data/ontario-surveys/{key}.png + index.json (POST /api/surveys/pictures/build, Admin). Shown Admins only until checked (/api/surveys/pictures, Admin).
/// </summary>
public static class OntarioSurveys
{
    public static readonly (string Key, string Label, string Colour)[] Kinds =
    {
        ("magnetics", "Ground magnetics", "#e53935"), ("vlf", "VLF-EM", "#8e24aa"), ("em", "EM (MaxMin, pulse, beep mat)", "#d81b60"),
        ("ip", "IP / resistivity", "#00acc1"), ("resistivity", "Resistivity", "#00838f"), ("self-potential", "Self-potential", "#6d4c41"),
        ("gravity", "Gravity", "#546e7a"), ("radiometric", "Radiometric", "#fdd835"), ("seismic", "Seismic", "#795548"),
        ("magnetotelluric", "Magnetotelluric", "#5e35b1"), ("downhole-geophysics", "Down-hole geophysics", "#ad1457"),
        ("air-magnetics", "Airborne magnetics", "#ff7043"), ("air-em", "Airborne EM", "#f06292"), ("air-vlf", "Airborne VLF", "#ba68c8"),
        ("air-radiometric", "Airborne radiometric", "#fff176"), ("air-gravity", "Airborne gravity", "#90a4ae"), ("lidar", "LiDAR", "#9e9e9e"),
        ("soil-till", "Soil / till sampling", "#fb8c00"), ("mmi", "MMI / enzyme leach", "#ef6c00"), ("sediment", "Lake / stream sediment", "#26a69a"),
        ("biogeochem", "Biogeochemical", "#7cb342"), ("grid", "Cut grid (line cutting)", "#ffffff"),
    };

    record Row(string Kind, bool Readings, bool Tie, bool Digital);
    static Dictionary<string, List<Row>>? cache; static DateTime cacheAt;
    static readonly SemaphoreSlim gate = new(1, 1);
    /// <summary>Every survey's kind and flags by report (about 56,000 small rows), kept 10 minutes: a SQL join with the work areas timed out.</summary>
    static async Task<Dictionary<string, List<Row>>> SummaryAsync(AppDbContext db)
    {
        if (cache is not null && DateTime.UtcNow - cacheAt < TimeSpan.FromMinutes(10)) return cache;
        await gate.WaitAsync();
        try
        {
            if (cache is not null && DateTime.UtcNow - cacheAt < TimeSpan.FromMinutes(10)) return cache;
            var rows = await db.OntarioSurveys.AsNoTracking().Select(x => new { x.TechId, x.Kind, x.ReadingPages, x.HasGridTie, x.HasDigitalData }).ToListAsync();
            cache = rows.GroupBy(x => x.TechId).ToDictionary(g => g.Key, g => g.Select(x => new Row(x.Kind, x.ReadingPages > 0, x.HasGridTie, x.HasDigitalData)).ToList());
            cacheAt = DateTime.UtcNow; return cache;
        }
        finally { gate.Release(); }
    }

    // ---------- step 2: survey pictures from readings in the reports ----------
    static string PicDir(IWebHostEnvironment env) => Path.Combine(env.ContentRootPath, "App_Data", "ontario-surveys");
    static JsonArray? picIndex; static DateTime picAt;
    static JsonArray Pictures(IWebHostEnvironment env)
    {
        var f = Path.Combine(PicDir(env), "index.json");
        if (!File.Exists(f)) return [];
        var at = File.GetLastWriteTimeUtc(f);
        if (picIndex is null || at != picAt) { picIndex = JsonNode.Parse(File.ReadAllText(f))!.AsArray(); picAt = at; }
        return picIndex;
    }

    // ---------- step 4: the reports' own vector maps, placed by their UTM ticks ----------
    static string MapDir(IWebHostEnvironment env) => Path.Combine(PicDir(env), "maps");
    sealed record MapPic(string Key, string[] Kinds, double W, double S, double E, double N, JsonNode Raw);
    static List<MapPic>? maps; static DateTime mapsAt; static readonly object mapsLock = new();
    /// <summary>maps/index.jsonl from map_pictures.py: one line per page tried; placed ones (why null) have key, bounds [w,s,e,n], kinds, datum, datumFrom, mpp. Held reports never get in (the script skips them).</summary>
    static List<MapPic> Maps(IWebHostEnvironment env)
    {
        var f = Path.Combine(MapDir(env), "index.jsonl");
        if (!File.Exists(f)) return [];
        var at = File.GetLastWriteTimeUtc(f);
        lock (mapsLock)
        {
            if (maps is not null && at == mapsAt) return maps;
            var list = new List<MapPic>(); var seen = new HashSet<string>();
            using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))   // the script may still be appending
            using (var rd = new StreamReader(fs))
                for (string? l; (l = rd.ReadLine()) is not null;)
                {
                    if (!l.Contains("\"why\": null")) continue;
                    JsonNode? o; try { o = JsonNode.Parse(l); } catch { continue; }
                    var key = o?["key"]?.GetValue<string>(); var bb = o?["bounds"]?.AsArray();
                    if (key is null || bb is null || !seen.Add(key)) continue;
                    var keep = new JsonObject { ["key"] = key, ["tech"] = o!["tech"]!.GetValue<string>(), ["file"] = o["file"]!.GetValue<string>(), ["page"] = o["page"]!.GetValue<int>(),
                        ["kinds"] = o["kinds"]!.DeepClone(), ["bounds"] = bb.DeepClone(), ["datum"] = o["datum"]?.GetValue<string>(), ["datumFrom"] = o["datumFrom"]?.GetValue<string>(), ["mpp"] = o["mpp"]?.GetValue<double>() };
                    list.Add(new MapPic(key, o["kinds"]!.AsArray().Select(k => k!.GetValue<string>()).ToArray(), (double)bb[0]!, (double)bb[1]!, (double)bb[2]!, (double)bb[3]!, keep));
                }
            maps = list; mapsAt = at; return maps;
        }
    }
    static Dictionary<string, Mark>? mapMarks;
    static Dictionary<string, Mark> MapMarks(IWebHostEnvironment env)
    {
        if (mapMarks is not null) return mapMarks;
        var f = Path.Combine(MapDir(env), "checked.json");
        mapMarks = File.Exists(f) ? JsonSerializer.Deserialize<Dictionary<string, Mark>>(File.ReadAllText(f)) ?? [] : [];
        return mapMarks;
    }

    // ---------- step 3: gold samples read from the reports' tables ----------
    sealed record GoldPt(double Lon, double Lat, double? Ppb, JsonNode Raw);
    sealed record GoldSet(string Made, List<GoldPt> Pts);
    static GoldSet? gold; static DateTime goldAt;
    /// <summary>gold-samples.json: pts = [lon, lat, ppb|null, au as printed, unit|null, unitFrom page|null, type, sample, file, page, techId, below detection]. Core / RC rows are dropped here.</summary>
    static GoldSet? Gold(IWebHostEnvironment env)
    {
        var f = Path.Combine(PicDir(env), "gold-samples.json");
        if (!File.Exists(f)) return null;
        var at = File.GetLastWriteTimeUtc(f);
        if (gold is not null && at == goldAt) return gold;
        var o = JsonNode.Parse(File.ReadAllText(f))!.AsObject();
        var pts = new List<GoldPt>();
        foreach (var p in o["pts"]!.AsArray())
        {
            var a = p!.AsArray(); var typ = a[6]?.GetValue<string>() ?? "";
            if (typ is "drill core" or "rc chips") continue;
            pts.Add(new GoldPt((double)a[0]!, (double)a[1]!, a[2] is null ? null : (double)a[2]!, a.DeepClone()));
        }
        gold = new GoldSet(o["made"]?.GetValue<string>() ?? "", pts); goldAt = at;
        return gold;
    }

    public sealed record Mark(bool Ok, string By, string At, string? Note);
    static Dictionary<string, Mark>? marks; static readonly SemaphoreSlim markLock = new(1, 1);
    static Dictionary<string, Mark> Marks(IWebHostEnvironment env)
    {
        if (marks is not null) return marks;
        var f = Path.Combine(PicDir(env), "checked.json");
        return marks = File.Exists(f) ? JsonSerializer.Deserialize<Dictionary<string, Mark>>(File.ReadAllText(f)) ?? [] : [];
    }

    /// <summary>Grids every placed survey in the readings folder (index.jsonl / index-maps.jsonl + CSVs) into a picture. Minutes for a few thousand.</summary>
    public static async Task<string> BuildPicturesAsync(IWebHostEnvironment env, string folder, CancellationToken ct)
    {
        var dir = PicDir(env); Directory.CreateDirectory(dir);
        var outList = new JsonArray(); int made = 0, failed = 0, skipped = 0; var same = new HashSet<string>();
        var done = new HashSet<string>();   // a report read both ways keeps its table (more readings, the exact numbers)
        foreach (var (idxName, suffix, kind) in new[] { ("index.jsonl", "", "magnetics"), ("index-maps.jsonl", "-map", "magnetics"), ("index-vlf.jsonl", "-vlf", "vlf") })
        {
            var idx = Path.Combine(folder, idxName);
            if (!File.Exists(idx)) continue;
            foreach (var line in await File.ReadAllLinesAsync(idx, ct))
            {
                ct.ThrowIfCancellationRequested();
                var r = JsonNode.Parse(line)!.AsObject();
                if (r["ok"]?.GetValue<bool>() != true) continue;
                string id = r["id"]!.GetValue<string>(), key = id + (suffix == "" ? "-table" : suffix);
                if (!done.Add(id + kind)) continue;
                int zone = r["zone"]!.GetValue<int>();
                var csv = Path.Combine(folder, id + suffix + ".csv");
                if (!File.Exists(csv)) continue;
                var rows = new List<SetData.Reading>();
                foreach (var l in File.ReadLines(csv).Skip(1))
                {
                    var c = l.Split(',');
                    if (c.Length >= 3 && double.TryParse(c[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var e) && double.TryParse(c[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var n)
                        && double.TryParse(c[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) rows.Add(new SetData.Reading(e, n, v));
                }
                // a reading with fewer than 3 others within 150 m is a stray (a misread row, a lone check reading): survey lines always have neighbours
                rows = Neighboured(rows);
                // separate grids in one report (readings more than ~1 km apart) each get their own picture
                var parts = Clusters(rows);
                for (int k = 0; k < parts.Count; k++)
                {
                    var part = parts[k]; var pkey = parts.Count > 1 ? $"{key}-{k + 1}" : key;
                    // only ground that is covered: 300+ readings over at least 150 m both ways, and not the same readings as one already made (a report filed twice)
                    if (part.Count < 300) { skipped++; continue; }
                    double w0 = part.Min(x => x.E), w1 = part.Max(x => x.E), s0 = part.Min(x => x.N), s1 = part.Max(x => x.N);
                    if (Math.Min(w1 - w0, s1 - s0) < 150) { skipped++; continue; }
                    if (!same.Add($"{part.Count}:{w0:0}:{s0:0}:{w1:0}:{s1:0}")) { skipped++; continue; }
                    try
                    {
                        var how = suffix == "-map" ? "values posted on the report's plan map, placed by its UTM ticks" : "printed reading table with UTM points";
                        var col = r["column"]?.GetValue<string>();
                        var (png, bounds, props) = kind == "vlf"
                            ? SetData.Grid(part, zone, null, $"{part.Count:N0} VLF-EM readings, the first signed column after the coordinates" + (col is null ? "" : $" (\"{col}\")") + $" ({how})", smooth: .3, maxRad: 250)
                            : SetData.Grid(part, zone, "nT", $"{part.Count:N0} total-field readings ({how})", smooth: .3, maxRad: 250);
                        await File.WriteAllBytesAsync(Path.Combine(dir, pkey + ".png"), png, ct);
                        var env0 = bounds.EnvelopeInternal;
                        outList.Add(new JsonObject
                        {
                            ["key"] = pkey, ["id"] = id, ["kind"] = kind, ["source"] = suffix == "-map" ? "map" : "table", ["column"] = r["column"]?.DeepClone(), ["readings"] = part.Count,
                            ["datum"] = r["datum"]?.GetValue<string>(), ["datums"] = r["datums"]?.DeepClone(), ["zone"] = zone, ["pages"] = r["pages"]?.DeepClone(), ["pagesN"] = r["pages_n"]?.DeepClone(),
                            ["bounds"] = new JsonArray(env0.MinX, env0.MinY, env0.MaxX, env0.MaxY), ["legend"] = props["legend"]?.DeepClone(), ["method"] = props["method"]?.DeepClone(),
                        });
                        made++;
                    }
                    catch (Exception) { failed++; }
                }
            }
        }
        await File.WriteAllTextAsync(Path.Combine(dir, "index.json"), outList.ToJsonString(), ct);
        return $"{made} pictures made, {skipped} left out (under 300 readings, one line only, or a copy), {failed} could not be gridded";
    }

    static List<SetData.Reading> Neighboured(List<SetData.Reading> rows)
    {
        var cells = new Dictionary<(int, int), List<int>>();
        for (int i = 0; i < rows.Count; i++) { var c = ((int)Math.Floor(rows[i].E / 150), (int)Math.Floor(rows[i].N / 150)); if (!cells.TryGetValue(c, out var l)) cells[c] = l = []; l.Add(i); }
        var keep = new List<SetData.Reading>(rows.Count);
        for (int i = 0; i < rows.Count; i++)
        {
            int cx = (int)Math.Floor(rows[i].E / 150), cy = (int)Math.Floor(rows[i].N / 150), n = 0;
            for (int dx = -1; dx <= 1 && n < 4; dx++) for (int dy = -1; dy <= 1 && n < 4; dy++)
                    if (cells.TryGetValue((cx + dx, cy + dy), out var l))
                        foreach (var j in l) { var ex = rows[j].E - rows[i].E; var ny = rows[j].N - rows[i].N; if (ex * ex + ny * ny <= 150 * 150) n++; }
            if (n >= 4) keep.Add(rows[i]);   // itself + 3
        }
        return keep;
    }

    /// <summary>Readings joined where they lie within ~1 km of each other (500 m cells, two cells round): one group per separate grid.</summary>
    static List<List<SetData.Reading>> Clusters(List<SetData.Reading> rows)
    {
        var cells = new Dictionary<(int, int), List<int>>();
        for (int i = 0; i < rows.Count; i++) { var c = ((int)Math.Floor(rows[i].E / 500), (int)Math.Floor(rows[i].N / 500)); if (!cells.TryGetValue(c, out var l)) cells[c] = l = []; l.Add(i); }
        var seen = new HashSet<(int, int)>(); var outp = new List<List<SetData.Reading>>();
        foreach (var start in cells.Keys)
        {
            if (!seen.Add(start)) continue;
            var group = new List<SetData.Reading>(); var q = new Queue<(int, int)>(); q.Enqueue(start);
            while (q.Count > 0)
            {
                var (x, y) = q.Dequeue(); group.AddRange(cells[(x, y)].Select(i => rows[i]));
                for (int dx = -2; dx <= 2; dx++) for (int dy = -2; dy <= 2; dy++) { var n = (x + dx, y + dy); if (cells.ContainsKey(n) && seen.Add(n)) q.Enqueue(n); }
            }
            outp.Add(group);
        }
        return outp.OrderByDescending(g => g.Count).ToList();
    }

    public static void Map(WebApplication app)
    {
        app.MapPost("/api/surveys/pictures/build", async (string? folder, IWebHostEnvironment env, CancellationToken ct) =>
            Results.Text(await BuildPicturesAsync(env, folder ?? @"D:\OreBrain-reports\ontario\surveys\readings", ct))).RequireAuthorization("Admin");
        app.MapGet("/api/surveys/pictures", (string? bbox, bool? wrong, IWebHostEnvironment env) =>
        {
            var b = (bbox ?? "").Split(',').Select(v => double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : double.NaN).ToArray();
            var all = Pictures(env); var marks = Marks(env);
            if (b.Length != 4 || b.Any(double.IsNaN))
                return Results.Json(new { n = all.Count, ok = marks.Values.Count(m => m.Ok), wrong = marks.Values.Count(m => !m.Ok) });
            var hit = all.Where(x => { var a = x!["bounds"]!.AsArray(); return (double)a[0]! <= b[2] && (double)a[2]! >= b[0] && (double)a[1]! <= b[3] && (double)a[3]! >= b[1]; })
                .Select(x => { var o = x!.DeepClone().AsObject(); o.Remove("checked"); if (marks.TryGetValue(o["key"]!.GetValue<string>(), out var m)) { o["checked"] = m.Ok; o["checkedBy"] = m.By; o["checkedAt"] = m.At; o["note"] = m.Note; } return o; })
                .Where(o => wrong == true || o["checked"]?.GetValue<bool>() != false)   // pictures marked wrong are left off unless asked for
                .Take(300).ToArray<JsonNode?>();
            return Results.Text(new JsonArray(hit).ToJsonString(), "application/json");
        }).RequireAuthorization("Admin");
        // an Admin's check, picture by picture, against its report page: ok = matches, else wrong (left off the map). Kept in App_Data/ontario-surveys/checked.json + -history.jsonl.
        app.MapPost("/api/surveys/pictures/{key}/check", async (string key, bool ok, string? note, HttpContext http, IWebHostEnvironment env) =>
        {
            if (!System.Text.RegularExpressions.Regex.IsMatch(key, "^[A-Za-z0-9-]{4,40}$") || !Pictures(env).Any(x => x!["key"]!.GetValue<string>() == key)) return Results.NotFound();
            var m = new Mark(ok, http.User.Identity?.Name ?? "?", DateTime.UtcNow.ToString("u"), string.IsNullOrWhiteSpace(note) ? null : note.Trim()[..Math.Min(note.Trim().Length, 300)]);
            await markLock.WaitAsync();
            try
            {
                var all = Marks(env); all[key] = m;
                var dir = PicDir(env);
                await File.WriteAllTextAsync(Path.Combine(dir, "checked.json"), JsonSerializer.Serialize(all));
                await File.AppendAllTextAsync(Path.Combine(dir, "checked-history.jsonl"), JsonSerializer.Serialize(new { key, m.Ok, m.By, m.At, m.Note }) + "\n");
                marks = null;
            }
            finally { markLock.Release(); }
            return Results.Json(m);
        }).RequireAuthorization("Admin");
        app.MapGet("/api/surveys/pictures/{key}.png", (string key, IWebHostEnvironment env) =>
        {
            if (!System.Text.RegularExpressions.Regex.IsMatch(key, "^[A-Za-z0-9-]{4,40}$")) return Results.NotFound();
            var f = Path.Combine(PicDir(env), key + ".png");
            return File.Exists(f) ? Results.File(f, "image/png") : Results.NotFound();
        }).RequireAuthorization("Admin");
        // step 4 (2026-12-25, Graham: "Start placing maps"): the reports' own vector survey maps placed by their UTM tick labels (Tools/ReadReports/map_pictures.py, free),
        // App_Data/ontario-surveys/maps (index.jsonl + {key}.webp). Admins only until checked; a map marked wrong is left off unless asked for.
        app.MapGet("/api/surveys/maps", (string? bbox, string? kinds, bool? wrong, IWebHostEnvironment env) =>
        {
            var all = Maps(env); var marks = MapMarks(env);
            var b = (bbox ?? "").Split(',').Select(v => double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : double.NaN).ToArray();
            if (b.Length != 4 || b.Any(double.IsNaN))
                return Results.Json(new { n = all.Count, kinds = all.SelectMany(m => m.Kinds).GroupBy(k => k).ToDictionary(g => g.Key, g => g.Count()), ok = marks.Values.Count(m => m.Ok), wrong = marks.Values.Count(m => !m.Ok) });
            var want = string.IsNullOrWhiteSpace(kinds) ? null : kinds.Split(',').ToHashSet();
            var hit = all.Where(m => m.W <= b[2] && m.E >= b[0] && m.S <= b[3] && m.N >= b[1] && (want is null || m.Kinds.Any(want.Contains)))
                .Select(m => (m, mk: marks.GetValueOrDefault(m.Key)))
                .Where(x => wrong == true || x.mk is null || x.mk.Ok)
                // the maps that best fill the view first: a sheet far bigger than the view or a tiny inset says little at this zoom
                .OrderBy(x => Math.Abs(Math.Log(Math.Max(1e-9, (x.m.E - x.m.W) * (x.m.N - x.m.S)) / Math.Max(1e-9, (b[2] - b[0]) * (b[3] - b[1])) * 4)))
                .Take(40)
                .Select(x => x.m.Raw.ToJsonString().TrimEnd('}') + (x.mk is null ? "" : $",\"checked\":{(x.mk.Ok ? "true" : "false")},\"checkedBy\":{JsonSerializer.Serialize(x.mk.By)},\"checkedAt\":{JsonSerializer.Serialize(x.mk.At)},\"note\":{JsonSerializer.Serialize(x.mk.Note)}") + "}");
            return Results.Text("[" + string.Join(",", hit) + "]", "application/json");
        }).RequireAuthorization("Admin");
        app.MapGet("/api/surveys/maps/{key}.webp", (string key, IWebHostEnvironment env) =>
        {
            if (!System.Text.RegularExpressions.Regex.IsMatch(key, "^[A-Za-z0-9-]{4,60}$")) return Results.NotFound();
            var f = Path.Combine(MapDir(env), key + ".webp");
            return File.Exists(f) ? Results.File(f, "image/webp") : Results.NotFound();
        }).RequireAuthorization("Admin");
        app.MapPost("/api/surveys/maps/{key}/check", async (string key, bool ok, string? note, HttpContext http, IWebHostEnvironment env) =>
        {
            if (!System.Text.RegularExpressions.Regex.IsMatch(key, "^[A-Za-z0-9-]{4,60}$") || !Maps(env).Any(m => m.Key == key)) return Results.NotFound();
            var m = new Mark(ok, http.User.Identity?.Name ?? "?", DateTime.UtcNow.ToString("u"), string.IsNullOrWhiteSpace(note) ? null : note.Trim()[..Math.Min(note.Trim().Length, 300)]);
            await markLock.WaitAsync();
            try
            {
                var all = MapMarks(env); all[key] = m;
                await File.WriteAllTextAsync(Path.Combine(MapDir(env), "checked.json"), JsonSerializer.Serialize(all));
                await File.AppendAllTextAsync(Path.Combine(MapDir(env), "checked-history.jsonl"), JsonSerializer.Serialize(new { key, m.Ok, m.By, m.At, m.Note }) + "\n");
                mapMarks = null;
            }
            finally { markLock.Release(); }
            return Results.Json(m);
        }).RequireAuthorization("Admin");
        // step 3 (2026-12-25, Graham: "Run the gold read"): gold in sample tables read by AI from the filed reports (Tools/ReadReports/step3_gold_build.py),
        // App_Data/ontario-surveys/gold-samples.json. Surface samples only (drill core / RC left out), Admins only until checked. No bbox = the counts.
        app.MapGet("/api/surveys/gold", (string? bbox, IWebHostEnvironment env) =>
        {
            var g = Gold(env);
            if (g is null) return Results.Json(new { n = 0 });
            var b = (bbox ?? "").Split(',').Select(v => double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : double.NaN).ToArray();
            if (b.Length != 4 || b.Any(double.IsNaN)) return Results.Json(new { n = g.Pts.Count, made = g.Made });
            // each point's JSON is written out as text: a cached JsonNode can't be put in a second JsonArray (it already has a parent)
            var hit = g.Pts.Where(p => p.Lon >= b[0] && p.Lon <= b[2] && p.Lat >= b[1] && p.Lat <= b[3]).OrderByDescending(p => p.Ppb ?? -1).Take(8000).Select(p => p.Raw.ToJsonString());
            return Results.Text("[" + string.Join(",", hit) + "]", "application/json");
        }).RequireAuthorization("Admin");

        app.MapGet("/api/surveys/kinds", async (AppDbContext db) =>
        {
            var n = await db.OntarioSurveys.AsNoTracking().GroupBy(s => s.Kind).Select(g => new { g.Key, n = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.n);
            return Results.Json(Kinds.Select(k => new { key = k.Key, label = k.Label, colour = k.Colour, n = n.GetValueOrDefault(k.Key) }));
        }).RequireAuthorization("DataRoom");

        app.MapGet("/api/surveys", async (string? bbox, int? z, string? kinds, string? need, AppDbContext db, HttpContext h) =>
        {
            var b = (bbox ?? "").Split(',').Select(v => double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : double.NaN).ToArray();
            if (b.Length != 4 || b.Any(double.IsNaN)) return Results.BadRequest("bbox=w,s,e,n");
            int zz = z ?? 6;
            if (zz < 9) return Results.Text("{\"type\":\"FeatureCollection\",\"features\":[],\"zoom\":true}", "application/json");
            double w = b[0], s = b[1], e = b[2], no = b[3], maxSpan = (e - w) * 1.5, px = 360.0 / (256 * Math.Pow(2, zz));
            var ks = (kinds ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet();
            var all = await SummaryAsync(db);
            bool Keep(Row x) => (ks.Count == 0 || ks.Contains(x.Kind)) && need switch { "readings" => x.Readings, "tie" => x.Tie, "digital" => x.Digital, _ => true };
            // the work areas in view first (cheap, no shapes), then only the ones holding a wanted survey get their shape
            var inBox = await db.AssessmentFiles.AsNoTracking()
                .Where(a => a.MinLon <= e && a.MaxLon >= w && a.MinLat <= no && a.MaxLat >= s && a.MaxLon - a.MinLon <= maxSpan)
                .Select(a => new { a.Id, a.TechId, a.YearTo }).ToListAsync();
            var kindsOf = new Dictionary<string, string[]>();
            foreach (var a in inBox)
                if (all.TryGetValue(a.TechId, out var list)) { var k = list.Where(Keep).Select(x => x.Kind).Distinct().ToArray(); if (k.Length > 0) kindsOf[a.TechId] = k; }
            var pick = inBox.Where(a => kindsOf.ContainsKey(a.TechId)).OrderByDescending(a => a.YearTo).Take(2500).ToList();
            var pickIds = pick.Select(a => a.Id).ToList();
            var shapes = await db.AssessmentFiles.AsNoTracking().Where(a => pickIds.Contains(a.Id) && a.Shape != null).Select(a => new { a.Id, a.Shape }).ToDictionaryAsync(a => a.Id, a => a.Shape);
            var rows = pick.Where(a => shapes.ContainsKey(a.Id)).Select(a => new { a.TechId, a.YearTo, Shape = shapes[a.Id] }).ToList();
            var sb = new StringBuilder("{\"type\":\"FeatureCollection\",\"features\":["); int n = 0;
            foreach (var r in rows)
            {
                var c = PublicGeo.Coords(TopologyPreservingSimplifier.Simplify(r.Shape!, px * 0.8));
                if (c.Length == 0) continue;
                if (n++ > 0) sb.Append(',');
                sb.Append("{\"type\":\"Feature\",\"properties\":").Append(JsonSerializer.Serialize(new { id = r.TechId, y = r.YearTo, k = kindsOf.GetValueOrDefault(r.TechId) ?? [] }))
                  .Append(",\"geometry\":").Append(c).Append('}');
            }
            sb.Append("],\"capped\":").Append(n >= 2500 ? "true" : "false").Append('}');
            h.Response.Headers.CacheControl = "private, max-age=600";
            return Results.Text(sb.ToString(), "application/json");
        }).RequireAuthorization("DataRoom");

        app.MapGet("/api/surveys/{techId}", async (string techId, AppDbContext db) =>
        {
            var a = await db.AssessmentFiles.AsNoTracking().Where(x => x.TechId == techId)
                .Select(x => new { x.TechId, x.Property, x.Township, x.YearFrom, x.YearTo, x.PerformedFor, x.WorkType }).FirstOrDefaultAsync();
            if (a is null) return Results.NotFound();
            var rows = await db.OntarioSurveys.AsNoTracking().Where(x => x.TechId == techId).OrderBy(x => x.Kind).Select(x => x.Detail).ToListAsync();
            var surveys = rows.Where(d => d != null).Select(d => JsonDocument.Parse(d!).RootElement).ToList();
            return Results.Json(new { a.TechId, a.Property, a.Township, a.YearFrom, a.YearTo, performedFor = PublicGeo.Who(a.PerformedFor), a.WorkType,
                                      labels = Kinds.ToDictionary(k => k.Key, k => k.Label), surveys });
        }).RequireAuthorization("DataRoom");
    }
}
