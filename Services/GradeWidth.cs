using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using OreBrain.Data;

namespace OreBrain.Services;

/// <summary>
/// Best gold interval per drill hole, from the AI-read report pages (Facts), for the grading table (2026-12-20). UNVERIFIED readings, Admin pages only.
/// Size = gram-metres (grade x length along the hole; true width is rarely printed). A result counts only when:
///  * its hole name matches a collar the province lists for the same report (so it has a place);
///  * it has a depth from and to, a gold value and a unit we know, and is not marked low confidence;
///  * it is not a lab standard, concentrate, sludge, quoted or doubtful figure, nor on the card-exclusions list; hand-checked corrections are used.
/// A figure the report says was rechecked or re-assayed is left out (the recheck is often far lower: coarse gold).
/// Samples are cut to 31.1 g/t (1 oz/t) so one spectacular speck can't carry a spot. Touching samples of 0.5 g/t or more are joined. A printed average is used
/// only where the single samples under it were not read. Reports in App_Data/held-reports.txt are never used; without that file nothing is.
/// </summary>
public static partial class GradeWidth
{
    const double Cut = 31.1, Floor = .5, MaxSample = 3.1, MaxAverage = 100;
    public sealed class Hole
    {
        public string Name { get; set; } = ""; public string Report { get; set; } = ""; public double Lat { get; set; } public double Lon { get; set; }
        public int Samples { get; set; } public double Gm { get; set; } public double Gpt { get; set; } public double From { get; set; } public double To { get; set; }
        public int Page { get; set; } public bool Printed { get; set; } public bool WasCut { get; set; }
        public bool TopChecked { get; set; }   // the interval's biggest sample (on Page) was read again by eye: Data/Seed/checked-values.json
    }
    sealed record Row(double From, double To, double G, int Page, bool High, bool Checked = false) { public double Len => To - From; }

    [GeneratedRegex(@"concentrate|mill test|bulk sample|sludge|quoted|doubt|\btill\b|not gold|proposed|duplicate of|check assay|re-?check|re-?assay|nugget|equivalent|\bcut\b.*average", RegexOptions.IgnoreCase)] private static partial Regex Unfit();

    static string? S(JsonElement e, string k) => e.TryGetProperty(k, out var v) && v.ValueKind != JsonValueKind.Null ? v.ToString() : null;
    static double? Num(string? s) => double.TryParse(s, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite, CultureInfo.InvariantCulture, out var v) ? v : null;
    static double? ToMetres(string? unit)
    {
        var u = (unit ?? "").Trim().ToLowerInvariant();
        return u.StartsWith("ft") || u.StartsWith("feet") || u is "'" or "f" or "p" ? .3048 : u is "m" or "metres" or "meters" || u.StartsWith("m ") ? 1 : null;
    }

    public static async Task<(List<Hole> Holes, string Note)> ReadAsync(AppDbContext db, IWebHostEnvironment web, CancellationToken ct)
    {
        var heldFile = Path.Combine(web.ContentRootPath, "App_Data", "held-reports.txt");
        if (!File.Exists(heldFile)) return ([], "no grades used: App_Data/held-reports.txt is missing");
        var held = (await File.ReadAllLinesAsync(heldFile, ct)).Select(x => x.Trim()).Where(x => x.Length > 0 && x[0] != '#').ToHashSet(StringComparer.OrdinalIgnoreCase);
        async Task<T[]> SeedAsync<T>(string f) { var p = Path.Combine(web.ContentRootPath, "Data", "Seed", f); return File.Exists(p) ? JsonSerializer.Deserialize<T[]>(await File.ReadAllTextAsync(p, ct), PropertyFacts.Web) ?? [] : []; }
        var checks = (await SeedAsync<PropertyFacts.Checked>("checked-values.json")).GroupBy(c => (c.Report, c.Page, c.Name, c.Was)).ToDictionary(g => g.Key, g => g.First());
        var wholes = (await SeedAsync<PropertyFacts.Whole>("whole-sample-assays.json")).ToLookup(w => w.Report);
        var skips = (await SeedAsync<PropertyFacts.Exclusion>("card-exclusions.json")).ToLookup(o => o.Report);

        db.Database.SetCommandTimeout(TimeSpan.FromMinutes(10));   // ~430k assay rows with their JSON (2026-12-22): the default 30 s timed out
        var facts = (await db.Facts.AsNoTracking().Where(f => f.Kind == "assay").Select(f => new { f.SourceDoc.TechId, f.PageNo, f.Name, f.Data, f.Confidence, f.Model, f.Run }).ToListAsync(ct)).Where(f => !held.Contains(f.TechId)).ToLookup(f => f.TechId);
        var ids = facts.Select(g => g.Key).ToHashSet();
        var collars = (await db.DrillHoles.AsNoTracking().Where(d => d.TechId != null && d.CompanyHoleId != null).Select(d => new { d.TechId, d.CompanyHoleId, d.Lat, d.Lon }).ToListAsync(ct)).Where(d => ids.Contains(d.TechId!)).ToLookup(d => d.TechId!);

        await PropertyFacts.RunsAsync(db, ct);   // "newest run" = loaded last, not the highest name (same as the card)
        var found = new List<Hole>(); int gold = 0, placed = 0;
        foreach (var rep in facts)
        {
            ct.ThrowIfCancellationRequested();
            // the same name at two different places in one report can't be told apart: leave it out
            var holes = collars[rep.Key].GroupBy(d => d.CompanyHoleId!.Trim().ToUpperInvariant()).Where(g => g.Max(d => d.Lat) - g.Min(d => d.Lat) < .001 && g.Max(d => d.Lon) - g.Min(d => d.Lon) < .0015)
                .Select(g => (Name: g.First().CompanyHoleId!.Trim(), g.First().Lat, g.First().Lon, Re: PropertyFacts.HoleIn(g.Key))).Where(h => h.Re is not null).OrderByDescending(h => h.Name.Length).ToList();
            var byHole = new Dictionary<string, List<Row>>();
            // one reading per page: Sonnet's if it read that page, and the newest run of that model; but a reading with gold placed down a hole (from-to) beats one
            // without (2026-12-22: a later Sonnet read of 42A01NE2049 p.33 gave the certificate's sample numbers only, and hid MS-1's 46.8 g/t that Haiku had tied to the log)
            foreach (var page in rep.GroupBy(f => f.PageNo))
            {
                static bool Placed(string data) { var e = JsonDocument.Parse(data).RootElement; return (S(e, "element") ?? "").ToLowerInvariant() is "au" or "gold" && S(e, "from") is not null && S(e, "to") is not null; }
                var best = page.GroupBy(x => (x.Model, x.Run)).OrderByDescending(g => g.Any(x => Placed(x.Data))).ThenByDescending(g => g.Key.Model == "sonnet")
                    .ThenByDescending(g => PropertyFacts.RunAge(g.Key.Run)).First().First();
                foreach (var f in page.Where(x => x.Model == best.Model && x.Run == best.Run))
                {
                    var d = JsonDocument.Parse(f.Data).RootElement;
                    if ((S(d, "element") ?? "").ToLowerInvariant() is not ("au" or "gold")) continue;
                    gold++;
                    string name = f.Name ?? S(d, "hole_or_sample") ?? "", note = S(d, "note") ?? "", raw = S(d, "value") ?? "";
                    if (f.Confidence is not ("high" or "medium") || PropertyFacts.LabStandardNote().IsMatch(note) || PropertyFacts.LabStandardName().IsMatch(name) || Unfit().IsMatch(note) || Unfit().IsMatch(name)) continue;
                    if (skips[rep.Key].Any(o => o.Sample is not null ? name.Contains(o.Sample) : f.PageNo >= o.From && f.PageNo <= o.To)) continue;
                    var chk = checks.GetValueOrDefault((rep.Key, f.PageNo, name, raw));
                    if (chk?.Drop is not null || ToMetres(S(d, "interval_unit")) is not { } k || Num(S(d, "from")) is not { } a || Num(S(d, "to")) is not { } b || b <= a) continue;
                    // nil, trace and "less than" are real results of nothing
                    double? g = Regex.IsMatch(raw, @"^\s*(<|nil\b|tr\b|trace|n\.?d)", RegexOptions.IgnoreCase) ? 0 : PropertyFacts.Gpt(chk?.Value ?? raw, chk?.Unit ?? S(d, "unit"));
                    if (g is null) continue;
                    // the hole from the sample's name, else from the reader's note; a bare run of digits is a sample number, not a hole
                    (string Name, double Lat, double Lon, Regex? Re) At(string s) => holes.FirstOrDefault(h => h.Re!.Match(s) is { Success: true } m && !(m.Length > 3 && m.Value.All(char.IsDigit)));
                    var hole = At(name); if (hole.Re is null) hole = At(Regex.Match(note, @"\b(hole|ddh)\b.{0,25}", RegexOptions.IgnoreCase).Value);
                    if (hole.Re is null) continue;
                    if (wholes[rep.Key].FirstOrDefault(w => Regex.IsMatch(name, $@"\b{Regex.Escape(w.Sample)}\b")) is { } whole) g = whole.Gpt;
                    placed++;
                    if (!byHole.TryGetValue(hole.Name, out var list)) byHole[hole.Name] = list = [];
                    list.Add(new Row(a * k, b * k, g.Value, f.PageNo, f.Confidence == "high", chk is not null));
                }
            }
            foreach (var (name, all) in byHole)
            {
                // lengths read as gold: a hole where the value keeps equalling the sample's length is not used
                if (all.Count(r => r.G > 0 && Math.Abs(r.G - r.Len) < .006) is >= 3 and var same && same * 4 >= all.Count(r => r.G > 0)) continue;
                // one figure per stretch: the first printed, not the highest
                var rows = all.OrderBy(r => r.Page).GroupBy(r => (Math.Round(r.From, 1), Math.Round(r.To, 1))).Select(g => g.First()).OrderBy(r => r.From).ThenBy(r => r.To).ToList();
                // a longer stretch with shorter ones inside it is an average of them
                var single = rows.Where(r => r.Len <= MaxSample && !rows.Any(o => o != r && o.From >= r.From - .02 && o.To <= r.To + .02 && o.Len < r.Len - .02)).ToList();
                Hole? top = null; var at = holes.First(h => h.Name == name);
                void Try(double from, double to, double gm, int page, bool printed, bool cut, bool ok)
                { if (gm > (top?.Gm ?? -1)) top = new Hole { Name = name, Report = rep.Key, Lat = at.Lat, Lon = at.Lon, From = from, To = to, Gm = gm, Gpt = gm / (to - from), Page = page, Printed = printed, WasCut = cut, TopChecked = ok }; }
                for (int i = 0; i < single.Count; i++)
                {
                    double end = single[i].To, gm = Math.Min(single[i].G, Cut) * single[i].Len; bool cut = single[i].G > Cut; int page = single[i].Page; double peak = gm; bool ok = single[i].Checked;
                    Try(single[i].From, end, gm, page, false, cut, ok);
                    if (single[i].G < Floor) continue;
                    for (int j = i + 1; j < single.Count && single[j].From <= end + .06; j++)
                    {
                        if (single[j].From < end - .06) continue;   // overlaps what is already counted
                        if (single[j].G < Floor) break;
                        double part = Math.Min(single[j].G, Cut) * single[j].Len; if (part > peak) { peak = part; page = single[j].Page; ok = single[j].Checked; }
                        gm += part; end = single[j].To; cut |= single[j].G > Cut; Try(single[i].From, end, gm, page, false, cut, ok);
                    }
                }
                foreach (var r in rows.Where(r => r.High && r.G >= Floor && r.Len > 0 && r.Len <= MaxAverage && !single.Contains(r)))
                {
                    var under = single.Where(s => s.To > r.From + .02 && s.From < r.To - .02).Sum(s => Math.Min(s.To, r.To) - Math.Max(s.From, r.From));
                    if (under < .5 * r.Len) Try(r.From, r.To, Math.Min(r.G, Cut) * r.Len, r.Page, r.Len > MaxSample, r.G > Cut, r.Checked);
                }
                if (top is null) continue;
                top.Samples = rows.Count; top.Gm = Math.Round(top.Gm, 2); top.Gpt = Math.Round(top.Gpt, 2); top.From = Math.Round(top.From, 2); top.To = Math.Round(top.To, 2);
                found.Add(top);
            }
        }
        return (found, $"{gold:N0} gold readings in {ids.Count:N0} reports; {placed:N0} tied to a mapped drill hole with depths, in {found.Count:N0} holes");
    }
}
