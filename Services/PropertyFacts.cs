using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using OreBrain.Data;

namespace OreBrain.Services;

/// <summary>
/// The property card's facts (2026-12-18): what has been read from the public reports whose work area touches a property of the set that
/// is on – each with its report and PDF page (wwwroot/assets/ob-facts.js). GET /api/facts/property?name=…
/// Test readings (Facts.IsTest) are returned in Development only; on a server they don't exist as far as this answer goes.
/// Where two models read the same page, Sonnet's reading is used (it was the better reader in the tests). Nothing here has been checked by a person.
/// Reports in App_Data/held-reports.txt (marked owner-only in the Kirkland Gold project) never show; without that file nothing does.
/// </summary>
public static partial class PropertyFacts
{
    const int TopAssays = 6, TopHoles = 8;
    [GeneratedRegex(@"^\s*(\d+(?:,\d{3})*(?:\.\d+)?|\.\d+)\s*$")] private static partial Regex PlainNumber();

    /// <summary>Grams per tonne, for ranking and as a rough guide; null for trace, nil, "less than" or a unit we don't know.</summary>
    public static double? Gpt(string? value, string? unit)
    {
        if (value is null || unit is null || PlainNumber().Match(value) is not { Success: true } m) return null;
        var v = double.Parse(m.Groups[1].Value.Replace(",", ""), CultureInfo.InvariantCulture);
        return Regex.Replace(unit.ToLowerInvariant(), @"\(.*|[^a-z]", "") switch
        {
            "ppb" => v / 1000, "ppm" or "gt" or "gmt" or "gtonne" or "gpt" or "gmtonne" or "gramstonne" => v,
            "oztonne" => v * 31.1035, "opt" or "ozpt" or "ozt" or "ozton" or "oztons" or "ozst" => v * 34.2857, _ => null,
        };
    }

    static string? S(JsonElement e, string k) => e.TryGetProperty(k, out var v) && v.ValueKind != JsonValueKind.Null ? v.ToString() : null;

    public static void Map(WebApplication app)
    {
        var tests = app.Environment.IsDevelopment();
        app.MapGet("/api/facts/property", async (string? name, HttpContext h, AppDbContext db) =>
        {
            h.Response.Headers.CacheControl = "private, no-store";
            if (await HighlightSets.CurrentAsync(h, db) is not { } set) return Results.NotFound();
            var prop = await db.HighlightProperties.AsNoTracking().FirstOrDefaultAsync(p => p.SetId == set.Id && p.Name == name);
            if (prop is null) return Results.NotFound();
            if (prop.Outline is not { IsEmpty: false } ground) return Results.Json(new { outline = false, test = tests, reports = Array.Empty<object>() });

            var heldFile = Path.Combine(app.Environment.ContentRootPath, "App_Data", "held-reports.txt");
            if (!File.Exists(heldFile)) { app.Logger.LogWarning("App_Data/held-reports.txt is missing: no report facts are shown"); return Results.Json(new { outline = true, test = tests, reports = Array.Empty<object>() }); }
            var held = (await File.ReadAllLinesAsync(heldFile)).Select(x => x.Trim()).Where(x => x.Length > 0 && x[0] != '#').ToHashSet(StringComparer.OrdinalIgnoreCase);
            var files = await db.AssessmentFiles.AsNoTracking()
                .Where(a => a.Shape != null && a.Shape.Intersects(ground) && db.SourceDocs.Any(d => d.TechId == a.TechId && db.Facts.Any(f => f.SourceDocId == d.Id && (tests || !f.IsTest))))
                .Select(a => new { a.TechId, a.YearFrom, a.YearTo, a.WorkGroup, a.Township }).ToListAsync();
            files.RemoveAll(f => held.Contains(f.TechId));
            var ids = files.Select(f => f.TechId).Distinct().ToList();
            var facts = await db.Facts.AsNoTracking().Where(f => ids.Contains(f.SourceDoc.TechId) && (tests || !f.IsTest))
                .Select(f => new { f.SourceDoc.TechId, f.SourceDoc.Pages, f.PageNo, f.Kind, f.Name, f.Data, f.Confidence, f.Model, f.Run }).ToListAsync();

            var reports = files.DistinctBy(f => f.TechId).Select(f =>
            {
                var mine = facts.Where(x => x.TechId == f.TechId).ToList();
                // one reading per page: Sonnet's if it read that page, and the newest run of that model
                var rows = mine.Where(x => x.Kind != "summary").GroupBy(x => x.PageNo).SelectMany(g =>
                {
                    var best = g.OrderByDescending(x => x.Model == "sonnet").ThenByDescending(x => x.Run).First();
                    return g.Where(x => x.Model == best.Model && x.Run == best.Run);
                }).Select(x => (x.PageNo, x.Kind, x.Name, x.Confidence, D: JsonDocument.Parse(x.Data).RootElement)).ToList();
                var sum = mine.Where(x => x.Kind == "summary").OrderByDescending(x => x.Model == "sonnet").FirstOrDefault();
                var gold = rows.Where(x => x.Kind == "assay" && (S(x.D, "element") ?? "").ToLowerInvariant() is "au" or "gold").ToList();
                var top = gold.Select(x => (x, G: Gpt(S(x.D, "value"), S(x.D, "unit")))).Where(x => x.G > 0).OrderByDescending(x => x.G).ToList();
                // low confidence never ranks or shows in the list: it goes in a closed "not sure" section
                var low = top.Where(t => t.x.Confidence == "low").ToList(); top.RemoveAll(t => t.x.Confidence == "low");
                object Row((int PageNo, string Kind, string? Name, string? Confidence, JsonElement D) x, double? g) => new
                {
                    name = x.Name, from = S(x.D, "from"), to = S(x.D, "to"), iu = S(x.D, "interval_unit"), value = S(x.D, "value"), unit = S(x.D, "unit"),
                    gpt = Math.Round(g!.Value, 2), page = x.PageNo, conf = x.Confidence,
                };
                var holes = rows.Where(x => x.Kind == "hole" && x.Name != null && x.Confidence != "low").ToList();
                return new
                {
                    id = f.TechId, year = f.YearTo ?? f.YearFrom, work = f.WorkGroup, township = f.Township, pages = mine.FirstOrDefault()?.Pages,
                    summary = sum is null ? null : S(JsonDocument.Parse(sum.Data).RootElement, "text"), summaryPage = sum?.PageNo,
                    goldCount = gold.Count, otherCount = rows.Count(x => x.Kind == "assay") - gold.Count, best = top.Count > 0 ? top[0].G : null,
                    gold = top.Take(TopAssays).Select(t => Row(t.x, t.G)), lowCount = low.Count, lowGold = low.Take(TopAssays).Select(t => Row(t.x, t.G)),
                    holeCount = holes.Select(x => x.Name).Distinct().Count(),
                    holes = holes.DistinctBy(x => x.Name).OrderBy(x => x.PageNo).Take(TopHoles).Select(x => new
                        { name = x.Name, az = S(x.D, "azimuth"), dip = S(x.D, "dip"), length = S(x.D, "length"), lu = S(x.D, "length_unit"), page = x.PageNo }),
                };
            }).OrderByDescending(r => r.best ?? -1).ThenByDescending(r => r.year).ToList();
            return Results.Json(new { outline = true, test = tests, reports });
        }).RequireAuthorization("DataRoom");

        // Samples traced by hand to the spot they were taken (Data/Seed/sample-spots.json), each with its report pages. Development only until a person has checked them.
        app.MapGet("/api/facts/spots", (HttpContext h) =>
        {
            h.Response.Headers.CacheControl = "private, no-store";
            var file = Path.Combine(app.Environment.ContentRootPath, "Data", "Seed", "sample-spots.json");
            return tests && File.Exists(file) ? Results.File(file, "application/json") : Results.Json(Array.Empty<object>());
        }).RequireAuthorization("DataRoom");
    }
}
