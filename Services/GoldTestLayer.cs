using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using OreBrain.Data;

namespace OreBrain.Services;

/// <summary>
/// /map layer "Gold results (test data)" (2026-12-20): the gold assays the AI read from the reports in run belt2 (Haiku and Sonnet, all IsTest, unchecked),
/// one point per drill hole where the sample names a collar the province lists for the same report (one place only), else one per report at the middle of its
/// work area. Reports with neither are left out and counted. GET /api/gold/test - Development only (IsTest never reaches a visitor): 404 anywhere else.
/// Same ranking rules as the property card (PropertyFacts): Sonnet's reading of a page beats Haiku's, low confidence never ranks, only units Gpt() knows are
/// converted, lab standards dropped, hand-checked corrections and drops (checked-values.json) and card exclusions applied. Held reports never show; without
/// App_Data/held-reports.txt nothing does. Every value carries its report and page. No authors or holders: report ids, hole names and numbers only.
/// </summary>
public static partial class GoldTestLayer
{
    const string Run = "belt2";
    const int TopValues = 5;
    static readonly TimeSpan Keep = TimeSpan.FromMinutes(10);
    static (DateTime At, object Body)? cache;
    static readonly SemaphoreSlim gate = new(1, 1);

    // copies of PropertyFacts' private / working-copy bits (keep alike)
    [GeneratedRegex(@"\bQC (certified |probable )?(standard|reference|control sample)|certified reference|probable standard|quality-control blank", RegexOptions.IgnoreCase)] private static partial Regex LabStandardNote();
    [GeneratedRegex(@"^\s*(STD|STANDARD|BLANK)\b", RegexOptions.IgnoreCase)] private static partial Regex LabStandardName();
    // from GradeWidth: figures that are not rock in place, or were rechecked
    [GeneratedRegex(@"concentrate|mill test|bulk sample|sludge|quoted|doubt|\btill\b|not gold|proposed|duplicate of|check assay|re-?check|re-?assay|nugget|equivalent", RegexOptions.IgnoreCase)] private static partial Regex Unfit();
    sealed record Checked(string Report, int Page, string Name, string Was, string? Value = null, string? Unit = null, string? Note = null, string? Drop = null);
    sealed record Exclusion(string Report, string Why, int From = 0, int To = 0, string? Sample = null, bool Gold = false, double? Lat = null, double? Lon = null);
    static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    static string? S(JsonElement e, string k) => e.TryGetProperty(k, out var v) && v.ValueKind != JsonValueKind.Null ? v.ToString() : null;

    /// <summary>PropertyFacts.HoleIn: a drill hole's company name inside a sample's name, never half a number.</summary>
    static Regex? HoleIn(string? hole)
    {
        var parts = Regex.Matches(hole ?? "", @"[A-Za-z]+|\d+").Select(m => m.Value).ToList();
        if (parts.Count < 2 || !parts.Any(p => char.IsDigit(p[0])) || parts.Sum(p => p.Length) < 3) return null;
        string P(IEnumerable<string> ps) => string.Join(@"[\s.\-_]*", ps.Select(p => char.IsDigit(p[0]) ? "0*" + (p.TrimStart('0') is { Length: > 0 } d ? d : "0") : p));
        var lead = parts.TakeWhile(p => char.IsLetter(p[0])).Count();
        var pat = lead > 0 && parts.Skip(lead).Count(p => char.IsDigit(p[0])) >= 2 ? $@"(?:{P(parts.Take(lead))}[\s.\-_]*)?{P(parts.Skip(lead))}" : P(parts);
        return new Regex($@"(?<![A-Za-z0-9.\-]){pat}(?![0-9])", RegexOptions.IgnoreCase);
    }

    public static void Map(WebApplication app)
    {
        var dev = app.Environment.IsDevelopment();
        app.MapGet("/api/gold/test", async (HttpContext h, AppDbContext db, CancellationToken ct) =>
        {
            if (!dev) return Results.NotFound();
            h.Response.Headers.CacheControl = "private, no-store";
            if (cache is { } c && DateTime.UtcNow - c.At < Keep) return Results.Json(c.Body);
            await gate.WaitAsync(ct);
            try
            {
                if (cache is { } c2 && DateTime.UtcNow - c2.At < Keep) return Results.Json(c2.Body);
                var body = await BuildAsync(db, app.Environment, ct);
                cache = (DateTime.UtcNow, body);
                return Results.Json(body);
            }
            finally { gate.Release(); }
        }).RequireAuthorization("DataRoom");
    }

    static async Task<object> BuildAsync(AppDbContext db, IWebHostEnvironment web, CancellationToken ct)
    {
        var heldFile = Path.Combine(web.ContentRootPath, "App_Data", "held-reports.txt");
        if (!File.Exists(heldFile)) return new { test = true, run = Run, note = "App_Data/held-reports.txt is missing: nothing shown", reports = 0, noPlace = 0, points = Array.Empty<object>() };
        var held = (await File.ReadAllLinesAsync(heldFile, ct)).Select(x => x.Trim()).Where(x => x.Length > 0 && x[0] != '#').ToHashSet(StringComparer.OrdinalIgnoreCase);
        async Task<T[]> SeedAsync<T>(string f) { var p = Path.Combine(web.ContentRootPath, "Data", "Seed", f); return File.Exists(p) ? JsonSerializer.Deserialize<T[]>(await File.ReadAllTextAsync(p, ct), Web) ?? [] : []; }
        var checks = (await SeedAsync<Checked>("checked-values.json")).GroupBy(c => (c.Report, c.Page, c.Name, c.Was)).ToDictionary(g => g.Key, g => g.First());
        // exclusions tied to a spot (Lat/Lon) depend on a property's outline: not used here
        var skips = (await SeedAsync<Exclusion>("card-exclusions.json")).Where(o => o.Lat is null || o.Lon is null).ToLookup(o => o.Report);

        // the pages Sonnet read in this run: Haiku's reading of those pages is not used
        var sonnetPages = (await db.Facts.AsNoTracking().Where(f => f.Run == Run && f.Model == "sonnet" && f.Kind != "summary")
            .Select(f => new { f.SourceDoc.TechId, f.PageNo }).Distinct().ToListAsync(ct)).Select(x => (x.TechId, x.PageNo)).ToHashSet();
        var raw = await db.Facts.AsNoTracking()
            .Where(f => f.Run == Run && f.IsTest && f.Kind == "assay" && (f.Model == "sonnet" || f.Model == "haiku") && f.Confidence != "low"
                && (f.Data.Contains("\"element\": \"Au\"") || f.Data.Contains("\"element\": \"gold\"")))
            .Select(f => new { f.SourceDoc.TechId, f.PageNo, f.Name, f.Data, f.Confidence, f.Model }).ToListAsync(ct);

        var rows = new List<(string Report, int Page, string? Name, string Value, string Unit, double G, string? From, string? To, string? Iu, string Model, string? Conf, bool Ok)>();
        foreach (var f in raw)
        {
            if (held.Contains(f.TechId)) continue;
            if (f.Model != "sonnet" && sonnetPages.Contains((f.TechId, f.PageNo))) continue;
            if (skips[f.TechId].Any(o => o.Sample != null ? f.Name?.Contains(o.Sample) == true : f.PageNo >= o.From && f.PageNo <= o.To)) continue;
            JsonElement d;
            try { d = JsonDocument.Parse(f.Data).RootElement; } catch (JsonException) { continue; }
            if ((S(d, "element") ?? "").ToLowerInvariant() is not ("au" or "gold")) continue;
            var note = S(d, "note") ?? "";
            if (LabStandardNote().IsMatch(note) || LabStandardName().IsMatch(f.Name ?? "") || Unfit().IsMatch(note)) continue;
            var was = S(d, "value");
            checks.TryGetValue((f.TechId, f.PageNo, f.Name ?? "", was ?? ""), out var chk);
            if (chk?.Drop != null) continue;
            var value = chk?.Value ?? was; var unit = chk?.Unit ?? S(d, "unit");
            if (PropertyFacts.Gpt(value, unit) is not { } g || g <= 0) continue;
            rows.Add((f.TechId, f.PageNo, f.Name, value!, unit!, g, S(d, "from"), S(d, "to"), S(d, "interval_unit"), f.Model, f.Confidence, chk != null));
        }

        var ids = rows.Select(r => r.Report).Distinct().ToList();
        var areas = (await db.AssessmentFiles.AsNoTracking().Where(a => ids.Contains(a.TechId)).Select(a => new { a.TechId, a.MinLat, a.MinLon, a.MaxLat, a.MaxLon }).ToListAsync(ct))
            .Where(a => a.MaxLat != 0 && a.MaxLon != 0).GroupBy(a => a.TechId)
            .ToDictionary(g => g.Key, g => (Lat: (g.Min(a => a.MinLat) + g.Max(a => a.MaxLat)) / 2, Lon: (g.Min(a => a.MinLon) + g.Max(a => a.MaxLon)) / 2));
        // collars of the same report; a name at two places in one report can't be told apart, so it is left out (as GradeWidth does)
        var collars = (await db.DrillHoles.AsNoTracking().Where(d => d.TechId != null && d.CompanyHoleId != null && ids.Contains(d.TechId)).Select(d => new { d.TechId, d.CompanyHoleId, d.Lat, d.Lon }).ToListAsync(ct))
            .GroupBy(d => d.TechId!).ToDictionary(r => r.Key, r => r.GroupBy(d => d.CompanyHoleId!.Trim().ToUpperInvariant())
                .Where(g => g.Max(d => d.Lat) - g.Min(d => d.Lat) < .001 && g.Max(d => d.Lon) - g.Min(d => d.Lon) < .0015)
                .Select(g => (Name: g.First().CompanyHoleId!.Trim(), g.First().Lat, g.First().Lon, Re: HoleIn(g.Key))).Where(h => h.Re is not null).OrderByDescending(h => h.Name.Length).ToList());

        var points = new List<object>(); int noPlace = 0, holePts = 0, reportPts = 0;
        foreach (var rep in rows.GroupBy(r => r.Report))
        {
            var holes = collars.TryGetValue(rep.Key, out var hl) ? hl : [];
            var placed = rep.Select(r => (r, H: holes.FirstOrDefault(h => h.Re!.IsMatch(r.Name ?? "")))).ToList();
            var area = areas.TryGetValue(rep.Key, out var a) ? a : ((double Lat, double Lon)?)null;
            if (area is null && placed.All(p => p.H.Name is null)) { noPlace++; continue; }
            foreach (var grp in placed.GroupBy(p => p.H.Name))
            {
                if (grp.Key is null && area is null) continue;   // samples with no hole match in a report with no work area
                var top = grp.Select(p => p.r).OrderByDescending(r => r.G).ThenBy(r => r.Model == "sonnet" ? 0 : 1)
                    .DistinctBy(r => (r.Name, Math.Round(r.G, 2), r.From, r.To)).Take(TopValues).ToList();
                var h = grp.First().H;
                if (grp.Key is null) reportPts++; else holePts++;
                points.Add(new
                {
                    kind = grp.Key is null ? "report" : "hole", report = rep.Key, hole = grp.Key,
                    lat = Math.Round(grp.Key is null ? area!.Value.Lat : h.Lat, 6), lon = Math.Round(grp.Key is null ? area!.Value.Lon : h.Lon, 6),
                    best = Math.Round(top[0].G, 2), count = grp.Count(),
                    values = top.Select(r => new
                    {
                        gpt = Math.Round(r.G, 2), value = r.Value, unit = r.Unit, name = r.Name, from = r.From, to = r.To, iu = r.Iu,
                        width = double.TryParse(r.From, NumberStyles.Float, CultureInfo.InvariantCulture, out var fr) && double.TryParse(r.To, NumberStyles.Float, CultureInfo.InvariantCulture, out var to) && to > fr ? Math.Round(to - fr, 2) : (double?)null,
                        page = r.Page, model = r.Model, conf = r.Conf, ok = r.Ok,
                    }),
                });
            }
        }
        return new { test = true, run = Run, note = "AI readings of run " + Run + ", not checked by a person: test data, Development only.", reports = rows.Select(r => r.Report).Distinct().Count() - noPlace, noPlace, holePoints = holePts, reportPoints = reportPts, points };
    }
}
