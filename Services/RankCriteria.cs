using System.Globalization;
using Microsoft.EntityFrameworkCore;
using OreBrain.Data;

namespace OreBrain.Services;

/// <summary>"Rank my property" › How the grade is worked out (2026-12-23, Graham: "show the ranking criteria", "let people change the criteria and it spits
/// out different property", "all this needs a sign in"). Same gate as the report (RankProperty.Allowed: Admins, partners once opened).
/// GET /api/rank/criteria = the grading table's lines, standard weights, levels and sources. GET /api/rank/find?w=key:weight,... = the best places in Ontario
/// with the person's own weights, scored from the stored grading file (Grading.LoadAsync), nothing rebuilt and nothing saved.
/// Kept apart from Grading.cs (owned by another session): the score and the 500 m folding follow Grading.Places / Grading.Rows - keep them alike.
/// Names come from MdiOccurrences as they are now (scrubbed of people), never from the grading file, which can still hold old names.</summary>
public static class RankCriteria
{
    const int MaxWeight = 50;

    public static void Map(WebApplication app)
    {
        app.MapGet("/api/rank/criteria", async (IWebHostEnvironment env, HttpContext h) =>
        {
            h.Response.Headers.CacheControl = "private, no-store";
            if (!RankProperty.Allowed(h.User, env)) return Results.StatusCode(403);
            var t = Grading.Current(env).Table; var book = await Grading.LoadAsync(env);
            return Results.Json(new
            {
                built = book?.BuiltUtc,
                grades = t.Grades.OrderByDescending(g => g.From).Select(g => new { g.Letter, g.From }),
                criteria = t.Criteria.Select(c => new { c.Key, c.Group, c.Label, c.Weight, c.Score, c.Why, c.Levels, c.Source, measured = book?.Keys.Contains(c.Key) == true }),
                missing = t.Missing.Select(m => new { m.Label, m.Why }),
                families = book?.Spots.Select(s => s.Family).Where(f => f.Length > 0).Distinct().Order() ?? Enumerable.Empty<string>(),
                maxWeight = MaxWeight,
            });
        }).RequireAuthorization("DataRoom");

        app.MapGet("/api/rank/find", async (string? w, string? family, string? land, int? n, AppDbContext db, IWebHostEnvironment env, HttpContext h, CancellationToken ct) =>
        {
            h.Response.Headers.CacheControl = "private, no-store";
            if (!RankProperty.Allowed(h.User, env)) return Results.StatusCode(403);
            if (await Grading.LoadAsync(env) is not { } book) return Results.Json(new { error = "The grading table has not been built yet." }, statusCode: 503);
            var t = Grading.Current(env).Table;
            var std = book.Keys.Select(k => t.Criteria.FirstOrDefault(c => c.Key == k)?.Weight ?? 0).ToArray();
            var mine = (double[])std.Clone();
            foreach (var part in (w ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                var kv = part.Split(':'); var i = kv.Length == 2 ? Array.IndexOf(book.Keys, kv[0].Trim()) : -1;
                if (i >= 0 && double.TryParse(kv[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var x)) mine[i] = Math.Clamp(x, 0, MaxWeight);
            }
            if (mine.Sum() <= 0) return Results.BadRequest(new { error = "Give at least one line a weight above 0." });
            bool Pot(string k) => (t.Criteria.FirstOrDefault(c => c.Key == k)?.Score ?? "potential") != "practical";
            double Part(Grading.Spot s, double[] wt, Func<string, bool> use)
            {
                double got = 0, of = 0;
                for (int i = 0; i < s.V.Length && i < wt.Length; i++) if (s.V[i] >= 0 && use(book.Keys[i])) { got += s.V[i] * wt[i]; of += wt[i]; }
                return of == 0 ? 0 : got / of * 100;
            }
            string Letter(double sc) => t.Grades.OrderByDescending(g => g.From).First(g => Math.Round(sc) >= g.From).Letter;

            var live = book.Spots.Where(s => s.Stop is null).ToList();
            var stdPlace = Grading.Places(book, t);   // the standard list, folded spots given their leader's place (as the report and claim search use)
            var rows = Fold(live.Select(s => (S: s, Sc: Part(s, mine, _ => true))));
            var of = rows.Count;
            var picked = rows.Select((r, i) => (r.S, r.Sc, r.More, Place: i + 1))
                .Where(r => string.IsNullOrEmpty(family) || r.S.Family == family)
                .Where(r => land switch { "open" => r.S.Land == "open", "notclosed" => r.S.Land != "closed", _ => true })
                .Take(Math.Clamp(n ?? 50, 10, 200)).ToList();
            var ids = picked.Select(p => p.S.Id).ToList();
            var names = await db.MdiOccurrences.AsNoTracking().Where(m => ids.Contains(m.MdiId)).Select(m => new { m.MdiId, m.Name, m.InfoLink }).ToDictionaryAsync(m => m.MdiId, ct);
            return Results.Json(new
            {
                of, built = book.BuiltUtc, changed = !mine.SequenceEqual(std),
                weights = book.Keys.Select((k, i) => new { key = k, weight = mine[i], standard = std[i] }),
                rows = picked.Select(p => new
                {
                    id = p.S.Id, name = names.GetValueOrDefault(p.S.Id)?.Name, link = names.GetValueOrDefault(p.S.Id)?.InfoLink ?? p.S.Link,
                    status = p.S.Status, metals = p.S.Metals, family = p.S.Family, township = p.S.Township, district = p.S.District,
                    lat = Math.Round(p.S.Lat, 5), lon = Math.Round(p.S.Lon, 5), land = p.S.Land, more = p.More,
                    place = p.Place, standardPlace = stdPlace.GetValueOrDefault(p.S.Id)?.Rank, score = Math.Round(p.Sc), grade = Letter(p.Sc),
                    potential = Math.Round(Part(p.S, mine, Pot)), practical = Math.Round(Part(p.S, mine, k => !Pot(k))),
                    lines = book.Keys.Select((k, i) => new { key = k, v = i < p.S.V.Length ? Math.Round(p.S.V[i], 2) : -1, why = i < p.S.Why.Length ? p.S.Why[i] : null }),
                }),
            });
        }).RequireAuthorization("DataRoom");
    }

    /// <summary>One place, one row: records of the same metal family within 500 m sit under the best of them (as Grading.Rows). Best first.</summary>
    internal static List<(Grading.Spot S, double Sc, int More)> Fold(IEnumerable<(Grading.Spot S, double Sc)> scored)
    {
        var grid = new Dictionary<(string, int, int), List<int>>(); var rows = new List<(Grading.Spot S, double Sc, int More)>();
        foreach (var (s, sc) in scored.OrderByDescending(x => x.Sc).ThenBy(x => x.S.Id, StringComparer.Ordinal))
        {
            int cx = (int)Math.Floor(s.Lon * 100), cy = (int)Math.Floor(s.Lat * 100), into = -1;
            foreach (var i in new[] { -1, 0, 1 }) foreach (var j in new[] { -1, 0, 1 })
                if (into < 0 && grid.TryGetValue((s.Family, cx + i, cy + j), out var c))
                    foreach (var r in c) if (Km(s.Lat, s.Lon, rows[r].S.Lat, rows[r].S.Lon) <= .5) { into = r; break; }
            if (into >= 0) { rows[into] = rows[into] with { More = rows[into].More + 1 }; continue; }
            rows.Add((s, sc, 0));
            if (!grid.TryGetValue((s.Family, cx, cy), out var cell)) grid[(s.Family, cx, cy)] = cell = [];
            cell.Add(rows.Count - 1);
        }
        return rows;
    }
    /// <summary>A record's overall score with the given weights (as Grading.Places): weighted average of the lines measured for it, out of 100.</summary>
    internal static double Score(Grading.Book book, Grading.Spot s, double[] wt)
    {
        double got = 0, of = 0;
        for (int i = 0; i < s.V.Length && i < wt.Length; i++) if (s.V[i] >= 0) { got += s.V[i] * wt[i]; of += wt[i]; }
        return of == 0 ? 0 : got / of * 100;
    }
    internal static double KmOf(double lat1, double lon1, double lat2, double lon2) => Km(lat1, lon1, lat2, lon2);
    static double Km(double lat1, double lon1, double lat2, double lon2)
    {
        double dy = (lat2 - lat1) * 111.2, dx = (lon2 - lon1) * 111.32 * Math.Cos((lat1 + lat2) / 2 * Math.PI / 180);
        return Math.Sqrt(dx * dx + dy * dy);
    }
}
