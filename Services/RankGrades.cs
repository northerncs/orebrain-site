namespace OreBrain.Services;

/// <summary>
/// The "Rank grades" layer on /map (2026-12-25, Graham: "heat map the whole of ontario if rank is selected" → option 1, and "match the heat map to the grade
/// so they are the same"): every graded MDI record in Ontario with its place on the grading table, so ob-rank-link.js can paint each square in the letter
/// Rank's card would give a pin there ("What's been found": the best graded record on the ground, else within 1 km of it; Grading.Places, as RankProperty).
/// Points only: id-less [lat, lon, rank, letter, status, metals, family] (status and metals for the pointer label, family for the metal choice, 2026-12-25); no names, no scores, no weights. Same gate as Rank (RankProperty.Allowed). Under /api/geo for gzip.
/// </summary>
public static class RankGrades
{
    static readonly object Gate = new();
    static (DateTime Built, string? Saved, DateTime At, object Body)? cache;

    public static void Map(WebApplication app)
    {
        app.MapGet("/api/geo/rankgrades", async (IWebHostEnvironment env, HttpContext h) =>
        {
            if (!RankProperty.Allowed(h.User, env)) return Results.StatusCode(403);
            h.Response.Headers.CacheControl = "private, no-store";
            var book = await Grading.LoadAsync(env);
            if (book is null) return Results.Json(new { pts = Array.Empty<object>(), of = 0 });
            var (table, saved) = Grading.Current(env);
            lock (Gate)
            {
                // the weights can change on the Admin page, so the places are worked out again at most once a minute, or at once for a new grading run
                if (cache is { } c && c.Built == book.BuiltUtc && c.Saved == saved && DateTime.UtcNow - c.At < TimeSpan.FromMinutes(1)) return Results.Json(c.Body);
            }
            var places = Grading.Places(book, table);
            var pts = book.Spots.Where(s => places.ContainsKey(s.Id)).Select(s => (s, p: places[s.Id])).OrderByDescending(x => x.p.Rank)   // worst first: the best is painted last
                .Select(x => new object[] { Math.Round(x.s.Lat, 4), Math.Round(x.s.Lon, 4), x.p.Rank, x.p.Grade, x.s.Status, string.Join(", ", x.s.Metals.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Take(3)), x.s.Family }).ToList();
            var body = new { pts, of = places.Values.Select(p => p.Of).FirstOrDefault(), built = book.BuiltUtc };
            lock (Gate) cache = (book.BuiltUtc, saved, DateTime.UtcNow, body);
            return Results.Json(body);
        }).RequireAuthorization();
    }
}
