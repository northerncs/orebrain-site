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

    /// <summary>A lab's whole-sample ("metallic screen") result, read off its certificate and listed by hand in Data/Seed/whole-sample-assays.json: the AI
    /// readings can't be trusted to tell one (Baldwin's report calls its fine-part figure a metallic screen). Also = other figures on the certificate.</summary>
    sealed record Whole(string Report, string Sample, string Hole, double Gpt, int Page, string? From = null, string? To = null, Other[]? Also = null);
    sealed record Other(double Gpt, int Page, string Label);
    /// <summary>Left off every card, checked by hand against the report: pages of another project, or one lab standard by sample number. Data/Seed/card-exclusions.json.</summary>
    sealed record Exclusion(string Report, string Why, int From = 0, int To = 0, string? Sample = null);
    /// <summary>A lab's own standards and blanks, as the reader marked them: not rock from the ground, so never a gold result.</summary>
    [GeneratedRegex(@"\bQC (certified |probable )?(standard|reference|control sample)|certified reference|probable standard|quality-control blank", RegexOptions.IgnoreCase)] private static partial Regex LabStandardNote();
    [GeneratedRegex(@"^\s*(STD|STANDARD|BLANK)\b", RegexOptions.IgnoreCase)] private static partial Regex LabStandardName();
    [GeneratedRegex(@"\b[A-Z]{0,2}\d{4,}\b", RegexOptions.RightToLeft)] private static partial Regex SampleNumber();
    static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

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

            var wholeFile = Path.Combine(app.Environment.ContentRootPath, "Data", "Seed", "whole-sample-assays.json");
            var wholes = (File.Exists(wholeFile) ? JsonSerializer.Deserialize<Whole[]>(await File.ReadAllTextAsync(wholeFile), Web) : null) ?? [];

            var skipFile = Path.Combine(app.Environment.ContentRootPath, "Data", "Seed", "card-exclusions.json");
            var skips = (File.Exists(skipFile) ? JsonSerializer.Deserialize<Exclusion[]>(await File.ReadAllTextAsync(skipFile), Web) : null) ?? [];

            var reports = files.DistinctBy(f => f.TechId).Select(f =>
            {
                var mine = facts.Where(x => x.TechId == f.TechId && !skips.Any(o => o.Report == f.TechId && (o.Sample != null ? x.Name?.Contains(o.Sample) == true : x.PageNo >= o.From && x.PageNo <= o.To))).ToList();
                // one reading per page: Sonnet's if it read that page, and the newest run of that model
                var rows = mine.Where(x => x.Kind != "summary").GroupBy(x => x.PageNo).SelectMany(g =>
                {
                    var best = g.OrderByDescending(x => x.Model == "sonnet").ThenByDescending(x => x.Run).First();
                    return g.Where(x => x.Model == best.Model && x.Run == best.Run);
                }).Select(x => (x.PageNo, x.Kind, x.Name, x.Confidence, D: JsonDocument.Parse(x.Data).RootElement)).ToList();
                var sum = mine.Where(x => x.Kind == "summary").OrderByDescending(x => x.Model == "sonnet").FirstOrDefault();
                var gold = rows.Where(x => x.Kind == "assay" && (S(x.D, "element") ?? "").ToLowerInvariant() is "au" or "gold"
                    && !LabStandardNote().IsMatch(S(x.D, "note") ?? "") && !LabStandardName().IsMatch(x.Name ?? "")).ToList();
                var top = gold.Select(x => (x, G: Gpt(S(x.D, "value"), S(x.D, "unit")))).Where(x => x.G > 0).OrderByDescending(x => x.G).ToList();
                // low confidence never ranks or shows in the list: it goes in a closed "not sure" section
                var low = top.Where(t => t.x.Confidence == "low").ToList(); top.RemoveAll(t => t.x.Confidence == "low");
                object Row((int PageNo, string Kind, string? Name, string? Confidence, JsonElement D) x, double? g, object? others = null) => new
                {
                    name = x.Name, from = S(x.D, "from"), to = S(x.D, "to"), iu = S(x.D, "interval_unit"), value = S(x.D, "value"), unit = S(x.D, "unit"),
                    gpt = Math.Round(g!.Value, 2), page = x.PageNo, conf = x.Confidence, others,
                };
                // one line per sample that has a whole-sample result: that first, every other figure read for it beside it with its own page
                var lines = new List<(double G, object Row)>();
                foreach (var w in wholes.Where(w => w.Report == f.TechId))
                {
                    var same = top.Where(t => t.x.Name is { } n && (Regex.IsMatch(n, $@"\b{Regex.Escape(w.Sample)}\b") || (w.From != null && n.Contains(w.Hole) && S(t.x.D, "from") == w.From))).ToList();
                    if (same.Count == 0) continue;
                    top.RemoveAll(same.Contains);
                    var iv = same.FirstOrDefault(t => S(t.x.D, "from") != null);
                    var others = same.Select(t => (G: Math.Round(t.G!.Value, 2), Page: t.x.PageNo, Label: "")).Concat((w.Also ?? []).Select(o => (G: o.Gpt, o.Page, o.Label)))
                        .Where(o => !(o.Page == w.Page && o.G == w.Gpt)).GroupBy(o => (o.G, o.Label))
                        .Select(g => new { gpt = g.Key.G, label = g.Key.Label, pages = g.Select(o => o.Page).Distinct().Order() });
                    lines.Add((w.Gpt, new
                    {
                        name = $"{w.Hole}, sample {w.Sample}", from = w.From ?? (iv.x.Name is null ? null : S(iv.x.D, "from")), to = w.To ?? (iv.x.Name is null ? null : S(iv.x.D, "to")),
                        iu = w.From != null ? "m" : iv.x.Name is null ? null : S(iv.x.D, "interval_unit"), value = w.Gpt.ToString(CultureInfo.InvariantCulture), unit = "g/t",
                        gpt = w.Gpt, page = w.Page, conf = "high", whole = true, others,
                    }));
                }
                // the same figure printed on two pages for one sample number is one line, with both pages
                foreach (var g in top.GroupBy(t => (N: SampleNumber().Match(t.x.Name ?? "") is { Success: true } m ? m.Value : $"{t.x.Name}|{t.x.PageNo}|{S(t.x.D, "from")}", G: Math.Round(t.G!.Value, 2))))
                {
                    var t = g.FirstOrDefault(t => S(t.x.D, "from") != null); if (t.x.Name is null) t = g.First();
                    var more = g.Select(o => o.x.PageNo).Where(p => p != t.x.PageNo).Distinct().Order().ToList();
                    lines.Add((t.G!.Value, Row(t.x, t.G, more.Count == 0 ? null : new[] { new { gpt = g.Key.G, label = "", pages = more } })));
                }
                lines = lines.OrderByDescending(l => l.G).ToList();
                var holes = rows.Where(x => x.Kind == "hole" && x.Name != null && x.Confidence != "low").ToList();
                return new
                {
                    id = f.TechId, year = f.YearTo ?? f.YearFrom, work = f.WorkGroup, township = f.Township, pages = mine.FirstOrDefault()?.Pages,
                    summary = sum is null ? null : S(JsonDocument.Parse(sum.Data).RootElement, "text"), summaryPage = sum?.PageNo,
                    goldCount = gold.Count, otherCount = rows.Count(x => x.Kind == "assay") - gold.Count, best = lines.Count > 0 ? lines[0].G : (double?)null,
                    gold = lines.Take(TopAssays).Select(l => l.Row), lowCount = low.Count, lowGold = low.Take(TopAssays).Select(t => Row(t.x, t.G)),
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
