using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OreBrain.Data;

namespace OreBrain.Services;

/// <summary>Public demo (2026-12-23, Graham: "a demo area that everyone can see", centred on Kirkland Gold's Eby-Otto, "shows what the software can do and
/// promotes our claims"). Page: /demo (Pages/Demo.cshtml, ob-demo.js; no sign-in, noindex like the whole site). Three parts, all public data:
/// - GET /api/demo/report = a SNAPSHOT of the Rank my property report for Eby-Otto's claims, made by an Admin (POST /api/demo/refresh, button on /demo),
///   kept in App_Data/demo-report.json. Built with the live card's rule (checked results only), so no unchecked AI reading reaches the public. Visitors never
///   start an MLAS query or a report.
/// - GET /api/demo/criteria = the grading lines by name, reason, levels and source, WITHOUT their weights (the method stays ours).
/// - GET /api/demo/find?w=key:0|1|2|3 = Off / Low / Normal / High per line (0, half, standard, double weight, worked out here), best places in the Kirkland
///   Lake area only, with Eby-Otto's own records marked. Weights are never sent.</summary>
public static class Demo
{
    /// <summary>Eby-Otto (Kirkland Gold set): its 10 claims and 5 leases, as HighlightClaims has them on 2026-12-23.</summary>
    public const string Query = "122210, 141080, 192312, 207124, 209176, 247630, 266415, 290927, 310340, 327167, LEA-108929, LEA-108930, LEA-108931, LEA-108932, LEA-109272";
    public const string Name = "Eby-Otto";
    // the area the re-ranking covers: about 45 x 45 km round Eby-Otto (Kirkland Lake camp, Larder Lake to the east, Matachewan side to the west)
    const double Lat = 48.088, Lon = -80.158, DLat = 0.2, DLon = 0.3;
    static readonly double[] Factor = [0, 0.5, 1, 2];

    static string File(IWebHostEnvironment env) => Path.Combine(env.ContentRootPath, "App_Data", "demo-report.json");

    public static void Map(WebApplication app)
    {
        app.MapGet("/api/demo/report", (IWebHostEnvironment env, HttpContext h) =>
        {
            h.Response.Headers.CacheControl = "public, max-age=300";
            return System.IO.File.Exists(File(env)) ? Results.Text(System.IO.File.ReadAllText(File(env)), "application/json") : Results.Json(new { error = "The demo report has not been made yet." }, statusCode: 503);
        });

        app.MapPost("/api/demo/refresh", async (AppDbContext db, IWebHostEnvironment env, ILoggerFactory lf, CancellationToken ct) =>
        {
            try
            {
                var rep = await RankProperty.BuildPublicAsync(Query, db, env, lf.CreateLogger("Demo"), ct);
                var node = System.Text.Json.Nodes.JsonNode.Parse(JsonSerializer.Serialize(rep, new JsonSerializerOptions(JsonSerializerDefaults.Web)))!;
                node["test"] = false; node["demo"] = true;   // checked results only (BuildPublicAsync), so no "test readings" note
                System.IO.File.WriteAllText(File(env), node.ToJsonString());
                return Results.Json(new { ok = true });
            }
            catch (Exception e) when (e is HttpRequestException or InvalidOperationException or TaskCanceledException or Microsoft.Data.SqlClient.SqlException)
            { return Results.Json(new { error = e is Microsoft.Data.SqlClient.SqlException ? "Our database was too slow just now (this PC is short of memory). Try again." : "The province's claims service (MLAS) didn't answer. Try again in a minute." }, statusCode: 502); }
        }).RequireAuthorization("Admin");

        app.MapGet("/api/demo/criteria", async (IWebHostEnvironment env, HttpContext h) =>
        {
            h.Response.Headers.CacheControl = "public, max-age=300";
            var t = Grading.Current(env).Table; var book = await Grading.LoadAsync(env);
            return Results.Json(new
            {
                grades = t.Grades.OrderByDescending(g => g.From).Select(g => new { g.Letter, g.From }),
                criteria = t.Criteria.Where(c => book?.Keys.Contains(c.Key) == true).Select(c => new { c.Key, c.Group, c.Label, c.Score, c.Why, c.Levels, c.Source }),
            });
        });

        app.MapGet("/api/demo/find", async (string? w, AppDbContext db, IWebHostEnvironment env, HttpContext h, CancellationToken ct) =>
        {
            h.Response.Headers.CacheControl = "private, no-store";
            if (await Grading.LoadAsync(env) is not { } book) return Results.Json(new { error = "Not ready yet." }, statusCode: 503);
            var t = Grading.Current(env).Table;
            var std = book.Keys.Select(k => t.Criteria.FirstOrDefault(c => c.Key == k)?.Weight ?? 0).ToArray();
            var mine = (double[])std.Clone();
            foreach (var part in (w ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                var kv = part.Split(':'); var i = kv.Length == 2 ? Array.IndexOf(book.Keys, kv[0].Trim()) : -1;
                if (i >= 0 && int.TryParse(kv[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var lv) && lv is >= 0 and <= 3) mine[i] = std[i] * Factor[lv];
            }
            if (mine.Sum() <= 0) return Results.BadRequest(new { error = "Turn at least one line on." });
            string Letter(double sc) => t.Grades.OrderByDescending(g => g.From).First(g => Math.Round(sc) >= g.From).Letter;
            var area = book.Spots.Where(s => s.Stop is null && Math.Abs(s.Lat - Lat) <= DLat && Math.Abs(s.Lon - Lon) <= DLon);
            var rows = RankCriteria.Fold(area.Select(s => (S: s, Sc: RankCriteria.Score(book, s, mine))));
            var stdRows = RankCriteria.Fold(area.Select(s => (S: s, Sc: RankCriteria.Score(book, s, std))));
            var stdPlace = new Dictionary<string, int>(); for (int i = 0; i < stdRows.Count; i++) stdPlace[stdRows[i].S.Id] = i + 1;
            int StdPlace(Grading.Spot s) => stdPlace.TryGetValue(s.Id, out var p) ? p   // grouped under a better record nearby: that record's place (as Grading.Places)
                : stdRows.Select((r, i) => (r, i)).Where(x => x.r.S.Family == s.Family && RankCriteria.KmOf(s.Lat, s.Lon, x.r.S.Lat, x.r.S.Lon) <= .5).Select(x => x.i + 1).FirstOrDefault();
            var ours = OurRecords(env);
            int Leader(List<(Grading.Spot S, double Sc, int More)> rs, Func<string, bool> mineId) => rs.FindIndex(r => mineId(r.S.Id)) + 1;
            var show = rows.Select((r, i) => (r, Place: i + 1)).Where(x => x.Place <= 15 || ours.ContainsKey(x.r.S.Id)).ToList();
            var ids = show.Select(x => x.r.S.Id).ToList();
            var names = await db.MdiOccurrences.AsNoTracking().Where(m => ids.Contains(m.MdiId)).Select(m => new { m.MdiId, m.Name, m.InfoLink }).ToDictionaryAsync(m => m.MdiId, ct);
            return Results.Json(new
            {
                of = rows.Count, changed = !mine.SequenceEqual(std),
                ours = new { place = Leader(rows, ours.ContainsKey), standard = Leader(stdRows, ours.ContainsKey), onGround = ours.ContainsValue(true) },
                rows = show.Select(x => new
                {
                    place = x.Place, standardPlace = StdPlace(x.r.S), name = names.GetValueOrDefault(x.r.S.Id)?.Name,
                    link = names.GetValueOrDefault(x.r.S.Id)?.InfoLink ?? x.r.S.Link, status = x.r.S.Status, metals = x.r.S.Metals, township = x.r.S.Township,
                    score = Math.Round(x.r.Sc), grade = Letter(x.r.Sc), more = x.r.More, ours = ours.TryGetValue(x.r.S.Id, out var o) ? (o ? "on" : "next") : null,
                }),
            });
        });
    }

    /// <summary>The MDI records on Eby-Otto's ground (true) or within 1 km of it (false), from the snapshot: the report rates ground by the record on it, else the best
    /// within 1 km, and Eby-Otto has none on it today (Todora is 60 m off), so "next to" counts too and is said so.</summary>
    static Dictionary<string, bool> OurRecords(IWebHostEnvironment env)
    {
        var set = new Dictionary<string, bool>();
        try
        {
            if (!System.IO.File.Exists(File(env))) return set;
            using var d = JsonDocument.Parse(System.IO.File.ReadAllText(File(env)));
            foreach (var r in d.RootElement.GetProperty("records").GetProperty("list").EnumerateArray())
                if (r.TryGetProperty("on", out var on) && (on.GetBoolean() || r.TryGetProperty("km", out var km) && km.GetDouble() <= 1)) set[r.GetProperty("id").GetString() ?? ""] = on.GetBoolean();
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or IOException) { }
        return set;
    }
}
