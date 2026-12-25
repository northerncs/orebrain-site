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
    internal sealed record Whole(string Report, string Sample, string Hole, double Gpt, int Page, string? From = null, string? To = null, Other[]? Also = null);
    internal sealed record Other(double Gpt, int Page, string Label);
    /// <summary>Left off the cards, checked against the report: pages of another project, one lab standard by sample number, or (Gold) only the gold results of those
    /// pages. With Lat/Lon = a sample traced to that spot: left off only where the spot is outside the property. Data/Seed/card-exclusions.json.</summary>
    internal sealed record Exclusion(string Report, string Why, int From = 0, int To = 0, string? Sample = null, bool Gold = false, double? Lat = null, double? Lon = null);
    /// <summary>A lab's own standards and blanks, as the reader marked them: not rock from the ground, so never a gold result.</summary>
    [GeneratedRegex(@"\bQC (certified |probable )?(standard|reference|control sample)|certified reference|probable standard|quality-control blank", RegexOptions.IgnoreCase)] internal static partial Regex LabStandardNote();
    [GeneratedRegex(@"^\s*(STD|STANDARD|BLANK)\b", RegexOptions.IgnoreCase)] internal static partial Regex LabStandardName();
    [GeneratedRegex(@"\b[A-Z]{0,2}\d{4,}\b", RegexOptions.RightToLeft)] private static partial Regex SampleNumber();
    internal static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    /// <summary>A value a second reader looked up on its page without being told ours (Data/Seed/checked-values.json). Drop = why it must not show; Value/Unit = a correction.</summary>
    internal sealed record Checked(string Report, int Page, string Name, string Was, string? Value = null, string? Unit = null, string? Note = null, string? Drop = null, string? Show = null, string? Person = null);
    // Person = the day a person read it off the page and agreed (Graham's reading list, Knowledge Base/2026-12-22-read-20-results.html)
    // Show = the name to print instead of the reader's (e.g. a sample named after the person who took it: never show people)

    /// <summary>Only results whose second read matched (checked-values.json / whole-sample-assays.json) reach the card, with no AI summaries, unchecked hole
    /// lists or low-confidence lists (2026-12-22, Graham: "go ahead"). Always outside Development; on this PC with Data:CheckedOnly=true, to preview the live card.</summary>
    /// Per request (2026-12-25, going-live plan decision 2): a login named in Data:Unverified (Roles or Logins) sees the unchecked readings too, labelled
    /// "Unverified AI readings"; everyone else on a server sees checked values only. Set by <see cref="UseUnverified"/>; RankProperty forces it on for its build.
    internal static bool CheckedOnly { get => flow.Value ?? CheckedOnlyDefault; set => flow.Value = value; }
    internal static bool CheckedOnlyDefault = true;
    static readonly AsyncLocal<bool?> flow = new();

    /// <summary>After sign-in: turns CheckedOnly off for this request when the login is listed in Data:Unverified:Roles / Data:Unverified:Logins (none by default).</summary>
    public static void UseUnverified(WebApplication app)
    {
        var roles = app.Configuration.GetSection("Data:Unverified:Roles").Get<string[]>() ?? [];
        var logins = (app.Configuration.GetSection("Data:Unverified:Logins").Get<string[]>() ?? []).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (roles.Length == 0 && logins.Count == 0) return;
        app.Use(async (h, next) =>
        {
            var u = h.User;
            if (CheckedOnlyDefault && u.Identity?.IsAuthenticated == true && (roles.Any(u.IsInRole) || (u.Identity.Name is { } n && logins.Contains(n))))
                flow.Value = false;
            await next();
        });
    }
    [GeneratedRegex(@"\bsludge\b", RegexOptions.IgnoreCase)] internal static partial Regex Sludge();
    /// <summary>checked-values.json, for Ask the Brain too.</summary>
    internal static async Task<Checked[]> ChecksAsync(string root, CancellationToken ct = default)
    {
        var file = Path.Combine(root, "Data", "Seed", "checked-values.json");
        return (File.Exists(file) ? JsonSerializer.Deserialize<Checked[]>(await File.ReadAllTextAsync(file, ct), Web) : null) ?? [];
    }
    /// <summary>A figure the report only repeats from older work (not its own lab sheet or log): shown below the lab results, never the headline.</summary>
    [GeneratedRegex(@"\bquot(ed|es|ing)\b|from an? (older|earlier|\d{4}) report|older (drilling|work)", RegexOptions.IgnoreCase)] private static partial Regex Quoted();

    const double OnGroundM = 25, EdgeShare = 0.05;   // a collar this close counts as on the ground; a work area with less than this share on it only touches the edge

    /// <summary>Finds a drill hole's company name inside a sample's name ("OM 83-54" in "83-54 / 1537"), never half a number ("1-22" in "1-2:2-7").</summary>
    internal static Regex? HoleIn(string? hole)
    {
        var parts = Regex.Matches(hole ?? "", @"[A-Za-z]+|\d+").Select(m => m.Value).ToList();
        if (parts.Count < 2 || !parts.Any(p => char.IsDigit(p[0])) || parts.Sum(p => p.Length) < 3) return null;
        string P(IEnumerable<string> ps) => string.Join(@"[\s.\-_]*", ps.Select(p => char.IsDigit(p[0]) ? "0*" + (p.TrimStart('0') is { Length: > 0 } d ? d : "0") : p));
        var lead = parts.TakeWhile(p => char.IsLetter(p[0])).Count();
        var pat = lead > 0 && parts.Skip(lead).Count(p => char.IsDigit(p[0])) >= 2 ? $@"(?:{P(parts.Take(lead))}[\s.\-_]*)?{P(parts.Skip(lead))}" : P(parts);
        return new Regex($@"(?<![A-Za-z0-9.\-]){pat}(?![0-9])", RegexOptions.IgnoreCase);
    }

    /// <summary>Which reading of a page wins (one reading per page): the one a second read checked (so a check keeps its line), then one whose gold
    /// samples have a hole depth (from and to: a newer reading listing lab numbers only must not push out one that tied them to a hole,
    /// e.g. 42A01NE2049 p.33; same rule as GradeWidth.cs, 2026-12-22), then Sonnet's, then the newest run. Cards and Ask the Brain both use it.</summary>
    internal static (string Model, string Run) Pick(IEnumerable<(string Model, string Run, string? Name, string Data)> page, string report, int pageNo, Checked[] checks)
    {
        static bool Placed(string data)
        {
            var d = JsonDocument.Parse(data).RootElement;
            return (S(d, "element") ?? "").ToLowerInvariant() is "au" or "gold" && S(d, "from") != null && S(d, "to") != null;
        }
        var mine = checks.Where(c => c.Report == report && c.Page == pageNo).ToList();
        return page.GroupBy(x => (x.Model, x.Run))
            .OrderByDescending(g => mine.Count > 0 && g.Any(x => mine.Any(c => c.Name == x.Name && c.Was == S(JsonDocument.Parse(x.Data).RootElement, "value"))))
            .ThenByDescending(g => g.Any(x => Placed(x.Data)))
            .ThenByDescending(g => g.Key.Model == "sonnet").ThenByDescending(g => RunAge(g.Key.Run)).First().Key;
    }

    /// <summary>When each reading run was first loaded (its lowest Fact id). "The newest run" is the run loaded last, never the highest name
    /// (audit DQ-9, 2026-12-22: by name "thierry-nb" and "test1" beat "recount2" and "area1"). A run not in the list yet is newest. Refreshed hourly.</summary>
    static Dictionary<string, long> runAge = new(); static DateTime runAt;
    internal static async Task RunsAsync(AppDbContext db, CancellationToken ct = default)
    {
        if (DateTime.UtcNow - runAt < TimeSpan.FromHours(1)) return;
        runAge = await db.Facts.AsNoTracking().GroupBy(x => x.Run).Select(g => new { g.Key, Id = g.Min(x => x.Id) }).ToDictionaryAsync(x => x.Key, x => x.Id, ct);
        runAt = DateTime.UtcNow;
    }
    internal static long RunAge(string run) => runAge.TryGetValue(run, out var i) ? i : long.MaxValue;

    /// <summary>"20000013644-4" -> "20000013644": the AFRI record a later PDF belongs to.</summary>
    internal static string Base(string techId) => Regex.Replace(techId, @"-\d+$", "");

    static string? S(JsonElement e, string k) => e.TryGetProperty(k, out var v) && v.ValueKind != JsonValueKind.Null ? v.ToString() : null;

    public static void Map(WebApplication app)
    {
        var tests = app.Environment.IsDevelopment();
        CheckedOnlyDefault = !tests || app.Configuration.GetValue<bool>("Data:CheckedOnly");
        app.MapGet("/api/facts/property", async (string? name, HttpContext h, AppDbContext db) =>
        {
            h.Response.Headers.CacheControl = "private, no-store";
            if (await HighlightSets.CurrentAsync(h, db) is not { } set) return Results.NotFound();
            var prop = await db.HighlightProperties.AsNoTracking().FirstOrDefaultAsync(p => p.SetId == set.Id && p.Name == name);
            if (prop is null) return Results.NotFound();
            if (prop.Outline is not { IsEmpty: false } ground) return Results.Json(new { outline = false, test = !CheckedOnly, checkedOnly = CheckedOnly, reports = Array.Empty<object>() });
            // the card takes 7-11 s to work out (2026-12-23 demo walk-through), so keep it 10 minutes; a change to the outline or to any hand-made list it reads starts again
            var key = $"{prop.Id}|{prop.MatchedUtc:O}|{ground.Area}|{Stamp(app.Environment)}|{CheckedOnly}";   // checked-only and unverified cards kept apart
            if (CardCache.TryGetValue(key, out var hit) && DateTime.UtcNow - hit.At < TimeSpan.FromMinutes(10)) return Results.Json(hit.Card);
            var card = new { outline = true, test = !CheckedOnly, checkedOnly = CheckedOnly, reports = await ReportsAsync(ground, db, app.Environment, app.Logger), known = await KnownResults.ForAsync(ground, app.Environment) };
            foreach (var old in CardCache.Where(x => DateTime.UtcNow - x.Value.At >= TimeSpan.FromMinutes(10)).Select(x => x.Key).ToList()) CardCache.TryRemove(old, out _);
            CardCache[key] = (DateTime.UtcNow, card);
            return Results.Json(card);
        }).RequireAuthorization("DataRoom");

        // Samples traced by hand to the spot they were taken (Data/Seed/sample-spots.json), each with its report pages. Development only until a person has checked them.
        app.MapGet("/api/facts/spots", (HttpContext h) =>
        {
            h.Response.Headers.CacheControl = "private, no-store";
            var file = Path.Combine(app.Environment.ContentRootPath, "Data", "Seed", "sample-spots.json");
            return tests && File.Exists(file) ? Results.File(file, "application/json") : Results.Json(Array.Empty<object>());
        }).RequireAuthorization("DataRoom");
    }

    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (DateTime At, object Card)> CardCache = new();

    /// <summary>When the hand-made lists the card reads last changed (a new reading run is caught by the 10 minutes).</summary>
    static string Stamp(IWebHostEnvironment env)
    {
        string[] files = [Path.Combine("App_Data", "held-reports.txt"), Path.Combine("Data", "Seed", "checked-values.json"), Path.Combine("Data", "Seed", "card-exclusions.json"),
            Path.Combine("Data", "Seed", "whole-sample-assays.json"), Path.Combine("Data", "Seed", "known-results.json")];
        return string.Join(",", files.Select(f => File.GetLastWriteTimeUtc(Path.Combine(env.ContentRootPath, f)).Ticks));
    }

    /// <summary>The card's reports for any piece of ground (a set's property, or "Rank my property"): facts read from reports whose work area touches it,
    /// best gold first, with every rule above. Test readings in Development only; held reports never; without held-reports.txt, nothing.</summary>
    internal static async Task<List<object>> ReportsAsync(NetTopologySuite.Geometries.Geometry ground, AppDbContext db, IWebHostEnvironment env, ILogger log)
    {
        await RunsAsync(db);
        const bool tests = true;   // AI readings are IsTest: with CheckedOnly only the checked ones get through below; without it (Development, or a Data:Unverified login) all, labelled
        var heldFile = Path.Combine(env.ContentRootPath, "App_Data", "held-reports.txt");
        if (!File.Exists(heldFile)) { log.LogWarning("App_Data/held-reports.txt is missing: no report facts are shown"); return []; }
        var held = (await File.ReadAllLinesAsync(heldFile)).Select(x => x.Trim()).Where(x => x.Length > 0 && x[0] != '#').ToHashSet(StringComparer.OrdinalIgnoreCase);
        // a report's 2nd and later PDFs are read as their own documents, "{id}-2", "{id}-3" (audit DQ-2, 2026-12-22): each is a report of its own on the card,
        // on its base report's work area; the card links them as that report's part N (ob-facts.js cite). Few of them (~230), so listed first.
        var partIds = await db.SourceDocs.AsNoTracking().Where(d => d.TechId.Contains("-")).Select(d => d.TechId).ToListAsync();   // parts with no readings drop out below
        var partBases = partIds.Select(Base).Distinct().ToList();
        var files = await db.AssessmentFiles.AsNoTracking()
            .Where(a => a.Shape != null && a.Shape.Intersects(ground) && db.SourceDocs.Any(d => d.TechId == a.TechId && db.Facts.Any(f => f.SourceDocId == d.Id && (tests || !f.IsTest))))
            .Select(a => new { a.TechId, a.YearFrom, a.YearTo, a.WorkGroup, a.Township, Share = a.Shape!.Intersection(ground).Area / a.Shape.Area }).ToListAsync();
        // a separate query: an OR inside the one above made SQL Server scan everything (30 s time-out)
        files.AddRange(await db.AssessmentFiles.AsNoTracking()
            .Where(a => partBases.Contains(a.TechId) && a.Shape != null && a.Shape.Intersects(ground))
            .Select(a => new { a.TechId, a.YearFrom, a.YearTo, a.WorkGroup, a.Township, Share = a.Shape!.Intersection(ground).Area / a.Shape.Area }).ToListAsync());
        files = files.DistinctBy(f => f.TechId).ToList();
        files.RemoveAll(f => held.Contains(f.TechId));
        var baseIds = files.Select(f => f.TechId).Distinct().ToList();
        files = files.Concat(files.SelectMany(f => partIds.Where(d => Base(d) == f.TechId)
            .Select(d => new { TechId = d, f.YearFrom, f.YearTo, f.WorkGroup, f.Township, f.Share }))).ToList();
        var ids = files.Select(f => f.TechId).Distinct().ToList();
        var facts = await db.Facts.AsNoTracking().Where(f => ids.Contains(f.SourceDoc.TechId) && (tests || !f.IsTest)).OrderBy(f => f.Id)
            .Select(f => new { f.SourceDoc.TechId, f.SourceDoc.Pages, f.PageNo, f.Kind, f.Name, f.Data, f.Confidence, f.Model, f.Run }).ToListAsync();
        var read = facts.Select(x => x.TechId).ToHashSet();
        files.RemoveAll(f => f.TechId.Contains('-') && !read.Contains(f.TechId));

        var collars = (await db.DrillHoles.AsNoTracking().Where(d => d.TechId != null && baseIds.Contains(d.TechId) && d.Shape != null && d.CompanyHoleId != null)
            .Select(d => new { d.TechId, d.CompanyHoleId, M = d.Shape!.Distance(ground) }).ToListAsync())
            .Select(d => (d.TechId, Re: HoleIn(d.CompanyHoleId), d.M, Len: d.CompanyHoleId!.Length)).Where(d => d.Re != null).OrderByDescending(d => d.Len).ToLookup(d => d.TechId);
        var checkFile = Path.Combine(env.ContentRootPath, "Data", "Seed", "checked-values.json");
        var checks = (File.Exists(checkFile) ? JsonSerializer.Deserialize<Checked[]>(await File.ReadAllTextAsync(checkFile), Web) : null) ?? [];
        var wholeFile = Path.Combine(env.ContentRootPath, "Data", "Seed", "whole-sample-assays.json");
        var wholes = (File.Exists(wholeFile) ? JsonSerializer.Deserialize<Whole[]>(await File.ReadAllTextAsync(wholeFile), Web) : null) ?? [];

        var skipFile = Path.Combine(env.ContentRootPath, "Data", "Seed", "card-exclusions.json");
        var skips = (File.Exists(skipFile) ? JsonSerializer.Deserialize<Exclusion[]>(await File.ReadAllTextAsync(skipFile), Web) : null) ?? [];

        bool Away(Exclusion o) => o.Lat is not { } la || o.Lon is not { } lo || !ground.Intersects(new NetTopologySuite.Geometries.Point(lo, la) { SRID = 4326 });
        skips = skips.Where(o => ids.Contains(o.Report) && Away(o)).ToArray();

        return files.DistinctBy(f => f.TechId).Select(f =>
        {
            var mine = facts.Where(x => x.TechId == f.TechId && !skips.Any(o => o.Report == f.TechId && !(o.Gold && x.Kind != "assay") && (o.Sample != null ? x.Name?.Contains(o.Sample) == true : x.PageNo >= o.From && x.PageNo <= o.To))).ToList();
            // one reading per page: Sonnet's if it read that page, and the newest run of that model
            var rows = mine.Where(x => x.Kind != "summary").GroupBy(x => x.PageNo).SelectMany(g =>
            {
                var best = Pick(g.Select(x => (x.Model, x.Run, x.Name, x.Data)), f.TechId, g.Key, checks);
                return g.Where(x => x.Model == best.Model && x.Run == best.Run);
            }).Select(x => (x.PageNo, x.Kind, x.Name, x.Confidence, D: JsonDocument.Parse(x.Data).RootElement)).ToList();
            var sum = mine.Where(x => x.Kind == "summary").OrderByDescending(x => x.Model == "sonnet").FirstOrDefault();
            var gold = rows.Where(x => x.Kind == "assay" && (S(x.D, "element") ?? "").ToLowerInvariant() is "au" or "gold"
                && !LabStandardNote().IsMatch(S(x.D, "note") ?? "") && !LabStandardName().IsMatch(x.Name ?? "")
                && !Sludge().IsMatch(x.Name ?? "") && !Sludge().IsMatch(S(x.D, "note") ?? "")).ToList();   // drill sludge is not a core assay (2026-12-22)
            // where the sample's hole starts: true on this ground, false off it, null when the province has no such hole for this report
            bool? HoleOn(string? n) { foreach (var c in collars[Base(f.TechId)]) if (c.Re!.IsMatch(n ?? "")) return c.M <= OnGroundM; return null; }
            // a certificate line names only the sample: use the hole another page of the same report gives for that number
            string? Num(string? n) => SampleNumber().Matches(Regex.Replace(n ?? "", @"(?<=\S.*)\(.*$", "")).Select(m => m.Value).FirstOrDefault(v => HoleOn(v) is null && !Regex.IsMatch(v, "^(18|19|20)\\d\\d$"));
            var bySample = new Dictionary<string, bool>();
            foreach (var w in wholes.Where(w => w.Report == f.TechId)) if (HoleOn(w.Hole) is { } o) bySample[w.Sample] = o;
            foreach (var x in gold) if (Num(x.Name) is { } k && HoleOn(x.Name) is { } o) bySample.TryAdd(k, o);
            bool? On(string? n) => HoleOn(n) ?? (Num(n) is { } k && bySample.TryGetValue(k, out var o) ? o : null);
            var off = gold.Count(x => On(x.Name) == false); gold.RemoveAll(x => On(x.Name) == false);
            Checked? Chk(string? n, int page, string? v) => checks.FirstOrDefault(c => c.Report == f.TechId && c.Page == page && c.Name == n && c.Was == v);
            gold.RemoveAll(x => Chk(x.Name, x.PageNo, S(x.D, "value"))?.Drop != null);
            var top = gold.Select(x => (x, C: Chk(x.Name, x.PageNo, S(x.D, "value")))).Select(t => (t.x, G: Gpt(t.C?.Value ?? S(t.x.D, "value"), t.C?.Unit ?? S(t.x.D, "unit")))).Where(x => x.G > 0).ToList();
            // low confidence never ranks or shows in the list: it goes in a closed "not sure" section
            var low = top.Where(t => t.x.Confidence == "low").ToList(); top.RemoveAll(t => t.x.Confidence == "low");
            if (CheckedOnly) low.Clear();
            object Row((int PageNo, string Kind, string? Name, string? Confidence, JsonElement D) x, double? g, object? others = null) => new
            {
                name = Chk(x.Name, x.PageNo, S(x.D, "value"))?.Show ?? x.Name, from = S(x.D, "from"), to = S(x.D, "to"), iu = S(x.D, "interval_unit"), value = Chk(x.Name, x.PageNo, S(x.D, "value"))?.Value ?? S(x.D, "value"), unit = Chk(x.Name, x.PageNo, S(x.D, "value"))?.Unit ?? S(x.D, "unit"),
                ok = Chk(x.Name, x.PageNo, S(x.D, "value")) != null, note = Chk(x.Name, x.PageNo, S(x.D, "value"))?.Note, person = Chk(x.Name, x.PageNo, S(x.D, "value"))?.Person,
                quoted = Quoted().IsMatch((S(x.D, "note") ?? "") + " " + Chk(x.Name, x.PageNo, S(x.D, "value"))?.Note), on = On(x.Name) ?? (f.Share >= 0.95 ? true : null),
                gpt = Math.Round(g!.Value, 2), page = x.PageNo, conf = x.Confidence, others,
            };
            // one line per sample that has a whole-sample result: that first, every other figure read for it beside it with its own page
            var lines = new List<(double G, object Row)>();
            foreach (var w in wholes.Where(w => w.Report == f.TechId && On(w.Hole) != false))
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
                    gpt = w.Gpt, page = w.Page, conf = "high", whole = true, ok = true, note = (string?)null, person = (string?)null, quoted = false, on = On(w.Hole) ?? (f.Share >= 0.95 ? true : (bool?)null), others,
                }));
            }
            // whole-sample lines (hand-checked) are made above from any reading of their sample; every other line needs its own second read
            if (CheckedOnly) top.RemoveAll(t => Chk(t.x.Name, t.x.PageNo, S(t.x.D, "value")) is null);
            string Key(string? n, int page, JsonElement d) => Num(n) ?? (S(d, "from") is { } a && collars[Base(f.TechId)].Select(c => c.Re!.Match(n ?? "")).FirstOrDefault(m => m.Success) is { } hole
                ? $"{Regex.Replace(hole.Value, @"^[A-Za-z\s]+|\W", "")}|{a}|{S(d, "to")}" : $"{n}|{page}|{S(d, "from")}");
            // one line per sample number (or per stretch of a hole): the first figure printed for it (not the highest), every other figure and page beside it
            foreach (var g in top.GroupBy(t => Key(t.x.Name, t.x.PageNo, t.x.D)))
            {
                var t = g.OrderBy(t => t.x.PageNo).First(); var first = Math.Round(t.G!.Value, 2);
                var others = g.Select(o => (G: Math.Round(o.G!.Value, 2), o.x.PageNo)).Where(o => o != (first, t.x.PageNo)).GroupBy(o => o.G)
                    .Select(o => new { gpt = o.Key, label = "", pages = o.Select(p => p.PageNo).Distinct().Order() }).ToList();
                lines.Add((t.G!.Value, Row(t.x, t.G, others.Count == 0 ? null : others)));
            }
            // where most of the work is off this ground, results known to be on it lead; any other says its place isn't confirmed
            var loose = f.Share < 0.5;
            bool Sure(object row) => (bool?)((dynamic)row).on == true;
            bool Q(object row) => (bool)((dynamic)row).quoted;
            lines = lines.OrderByDescending(l => !loose || Sure(l.Row)).ThenBy(l => Q(l.Row)).ThenByDescending(l => l.G).ToList();
            var why = skips.Where(o => o.Report == f.TechId).Select(o => (o.Why, N: facts.Where(x => x.TechId == f.TechId && x.Kind == "assay" && (o.Sample != null ? x.Name?.Contains(o.Sample) == true : x.PageNo >= o.From && x.PageNo <= o.To)).Any()))
                .Where(o => o.N).Select(o => Regex.Replace(o.Why, @"[:(].*$", "").Trim()).GroupBy(o => o).Select(g => g.Key).ToList();
            var holes = rows.Where(x => !CheckedOnly && x.Kind == "hole" && x.Name != null && x.Confidence != "low" && On(x.Name) != false).ToList();
            return new
            {
                id = f.TechId, year = f.YearTo ?? f.YearFrom, work = f.WorkGroup, township = f.Township, pages = mine.FirstOrDefault()?.Pages,
                summary = sum is null || CheckedOnly ? null : S(JsonDocument.Parse(sum.Data).RootElement, "text"), summaryPage = sum?.PageNo,
                goldCount = CheckedOnly ? lines.Count : gold.Count, off, edge = f.Share < EdgeShare, share = Math.Round(100 * f.Share, 1), best = lines.Count > 0 ? lines[0].G : (double?)null, sure = !loose || lines.Count > 0 && Sure(lines[0].Row), why,
                gold = lines.Take(TopAssays).Select(l => l.Row), lowCount = low.Count, lowGold = low.Take(TopAssays).Select(t => Row(t.x, t.G)),
                holeCount = holes.Select(x => x.Name).Distinct().Count(),
                holes = holes.DistinctBy(x => x.Name).OrderBy(x => x.PageNo).Take(TopHoles).Select(x => new
                    { name = x.Name, az = S(x.D, "azimuth"), dip = S(x.D, "dip"), length = S(x.D, "length"), lu = S(x.D, "length_unit"), page = x.PageNo }),
            };
        }).Where(r => !CheckedOnly || r.best != null).OrderBy(r => r.edge).ThenByDescending(r => r.sure).ThenByDescending(r => r.best ?? -1).ThenByDescending(r => r.year).ToList<object>();
    }
}
