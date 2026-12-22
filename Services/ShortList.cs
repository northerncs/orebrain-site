using System.Text.Json;
using System.Text.Json.Nodes;

namespace OreBrain.Services;

/// <summary>
/// /map layer "Short-listed areas" (2026-12-22, Graham: "Yes, add them"): the two area short lists made by Tools/ReadReports (rank_areas.py = rich camps C1-C15,
/// rank_hidden.py = strong geology with little recorded work H1-H15, score_words.py = H areas ranked by what their downloaded reports say), drawn as outlines.
/// Data: Data/Seed/short-list-areas.json, made by Tools/ReadReports/make_shortlist_layer.py (run it again after a new list). GET /api/shortlist, **Admins only**:
/// the points are our method, not for clients. Showing names that name a person are replaced (PersonNames), as everywhere else.
/// </summary>
public static class ShortList
{
    static JsonNode? cache;
    static DateTime cacheAt;

    public static void Map(WebApplication app)
    {
        app.MapGet("/api/shortlist", (HttpContext h, IWebHostEnvironment web) =>
        {
            h.Response.Headers.CacheControl = "private, no-store";
            var path = Path.Combine(web.ContentRootPath, "Data", "Seed", "short-list-areas.json");
            if (!File.Exists(path)) return Results.NotFound();
            var at = File.GetLastWriteTimeUtc(path);
            if (cache is null || at != cacheAt)
            {
                var d = JsonNode.Parse(File.ReadAllText(path))!;
                foreach (var a in d["areas"]!.AsArray())
                {
                    if (a?["best"] is not JsonArray best) continue;
                    for (var i = 0; i < best.Count; i++)
                    {
                        var s = best[i]!.GetValue<string>();
                        var cut = s.IndexOf(" (", StringComparison.Ordinal);
                        var name = cut > 0 ? s[..cut] : s;
                        if (PersonNames.Looks(name)) best[i] = "Named after a person" + (cut > 0 ? s[cut..] : "");
                    }
                }
                cache = d; cacheAt = at;
            }
            return Results.Text(cache.ToJsonString(), "application/json");
        }).RequireAuthorization("Admin");
    }
}
