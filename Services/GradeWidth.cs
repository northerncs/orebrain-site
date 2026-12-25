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
/// A lab certificate's gold (sample number, no depth) is placed by its sample number where a drill-log reading of the same report, any of its PDFs and any
/// element, gives that number one hole and stretch (2026-12-23: Young Davidson's and Moss's certificates are in later PDFs, the logs in the first).
/// </summary>
public static partial class GradeWidth
{
    const double Cut = 31.1, Floor = .5, MaxSample = 3.1, MaxAverage = 100;
    public sealed class Hole
    {
        public string Name { get; set; } = ""; public string Report { get; set; } = ""; public double Lat { get; set; } public double Lon { get; set; }
        public int Samples { get; set; } public double Gm { get; set; } public double Gpt { get; set; } public double From { get; set; } public double To { get; set; }
        public int Page { get; set; } public int Part { get; set; } public bool Printed { get; set; } public bool WasCut { get; set; }
        public bool TopChecked { get; set; }   // the interval's biggest sample (on Page) was read again by eye: Data/Seed/checked-values.json
    }
    sealed record Row(double From, double To, double G, int Page, bool High, bool Checked = false, int Part = 1) { public double Len => To - From; }
    static int PartOf(string techId) => Regex.Match(techId, @"-(\d+)$") is { Success: true } m ? int.Parse(m.Groups[1].Value) : 1;

    /// <summary>Lab sample numbers in a reading's name (4+ digits, an optional letter prefix), not the hole's own name (same rule as PackGold).</summary>
    static IEnumerable<string> SampleNos(string name, string hole)
    {
        var own = Regex.Replace(hole.ToUpperInvariant(), "[^A-Z0-9]", "");
        return Regex.Matches(name.ToUpperInvariant(), @"(?<![A-Z0-9.\-])[A-Z]{0,3}\d{4,}[A-Z]?(?![A-Z0-9])").Select(m => m.Value).Where(v => v != own && !own.EndsWith(v)).Distinct();
    }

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
        // runs read by a script from the text layer (drill-script, drill-script-2, cert-script) are left out until their units are fixed: 2026-12-23 they stored
        // ppb as g/t and oz/t (TM-11-62 "1323 g/t", M-11-06 "1430 oz/t") and put wrong spots at the top
        var facts = (await db.Facts.AsNoTracking().Where(f => f.Kind == "assay" && !f.Run.Contains("script")).Select(f => new { f.SourceDoc.TechId, f.PageNo, f.Name, f.Data, f.Confidence, f.Model, f.Run }).ToListAsync(ct)).Where(f => !held.Contains(f.TechId) && !held.Contains(PropertyFacts.Base(f.TechId))).ToLookup(f => PropertyFacts.Base(f.TechId));
        var ids = facts.Select(g => g.Key).ToHashSet();
        var collars = (await db.DrillHoles.AsNoTracking().Where(d => d.TechId != null && d.CompanyHoleId != null).Select(d => new { d.TechId, d.CompanyHoleId, d.Lat, d.Lon }).ToListAsync(ct)).Where(d => ids.Contains(d.TechId!)).ToLookup(d => d.TechId!);

        await PropertyFacts.RunsAsync(db, ct);   // "newest run" = loaded last, not the highest name (same as the card)
        var found = new List<Hole>(); int gold = 0, placed = 0, joined = 0;
        foreach (var rep in facts)
        {
            ct.ThrowIfCancellationRequested();
            // the same name at two different places in one report can't be told apart: leave it out
            var holes = collars[rep.Key].GroupBy(d => d.CompanyHoleId!.Trim().ToUpperInvariant()).Where(g => g.Max(d => d.Lat) - g.Min(d => d.Lat) < .001 && g.Max(d => d.Lon) - g.Min(d => d.Lon) < .0015)
                .Select(g => (Name: g.First().CompanyHoleId!.Trim(), g.First().Lat, g.First().Lon, Re: PropertyFacts.HoleIn(g.Key))).Where(h => h.Re is not null).OrderByDescending(h => h.Name.Length).ToList();
            var byHole = new Dictionary<string, List<Row>>();
            // the hole from a name, else none; a bare run of digits is a sample number, not a hole
            (string Name, double Lat, double Lon, Regex? Re) AtHole(string s) => holes.FirstOrDefault(h => h.Re!.Match(s) is { Success: true } m && !(m.Length > 3 && m.Value.All(char.IsDigit)));
            var stretch = new List<(string No, string Hole, double From, double To)>();   // sample number -> hole and stretch, from any reading with both
            var waiting = new List<(string Name, double G, int Page, bool High, bool Checked, int Part)>();
            // one reading per page: Sonnet's if it read that page, and the newest run of that model; but a reading with gold placed down a hole (from-to) beats one
            // without (2026-12-22: a later Sonnet read of 42A01NE2049 p.33 gave the certificate's sample numbers only, and hid MS-1's 46.8 g/t that Haiku had tied to the log)
            foreach (var page in rep.GroupBy(f => (f.TechId, f.PageNo)))
            {
                static bool Placed(string data) { var e = JsonDocument.Parse(data).RootElement; return (S(e, "element") ?? "").ToLowerInvariant() is "au" or "gold" && S(e, "from") is not null && S(e, "to") is not null; }
                var best = page.GroupBy(x => (x.Model, x.Run)).OrderByDescending(g => g.Any(x => Placed(x.Data))).ThenByDescending(g => g.Key.Model == "sonnet")
                    .ThenByDescending(g => PropertyFacts.RunAge(g.Key.Run)).First().First();
                foreach (var f in page.Where(x => x.Model == best.Model && x.Run == best.Run))
                {
                    var d = JsonDocument.Parse(f.Data).RootElement;
                    string doc = f.TechId; int part = PartOf(doc);
                    if ((S(d, "element") ?? "").ToLowerInvariant() is not ("au" or "gold"))
                    {   // other elements still tie sample numbers to a hole and depth
                        if (f.Confidence is "high" or "medium" && ToMetres(S(d, "interval_unit")) is { } km && Num(S(d, "from")) is { } fa && Num(S(d, "to")) is { } fb && fb > fa
                            && (f.Name ?? S(d, "hole_or_sample")) is { } nm && AtHole(nm).Re is not null)
                            stretch.AddRange(SampleNos(nm, AtHole(nm).Name).Select(no => (no, AtHole(nm).Name, Math.Round(fa * km, 2), Math.Round(fb * km, 2))));
                        continue;
                    }
                    gold++;
                    string name = f.Name ?? S(d, "hole_or_sample") ?? "", note = S(d, "note") ?? "", raw = S(d, "value") ?? "";
                    if (f.Confidence is not ("high" or "medium") || PropertyFacts.LabStandardNote().IsMatch(note) || PropertyFacts.LabStandardName().IsMatch(name) || Unfit().IsMatch(note) || Unfit().IsMatch(name)) continue;
                    if (skips[doc].Any(o => o.Sample is not null ? name.Contains(o.Sample) : f.PageNo >= o.From && f.PageNo <= o.To)) continue;
                    var chk = checks.GetValueOrDefault((doc, f.PageNo, name, raw));
                    if (chk?.Drop is not null) continue;
                    // outside Development (or Data:CheckedOnly=true) only values read a second time off their page, or a lab's whole-sample result, count: the card's rule, read from the site-wide default (never the per-request CheckedOnly) because the grade file is shared by everyone; 2026-12-25 going-live audit SEC-4
                    if (PropertyFacts.CheckedOnlyDefault && chk is null && !wholes[doc].Any(w => Regex.IsMatch(name, $@"\b{Regex.Escape(w.Sample)}\b"))) continue;
                    // nil, trace and "less than" are real results of nothing
                    double? g = Regex.IsMatch(raw, @"^\s*(<|nil\b|tr\b|trace|n\.?d)", RegexOptions.IgnoreCase) ? 0 : PropertyFacts.Gpt(chk?.Value ?? raw, chk?.Unit ?? S(d, "unit"));
                    if (g is null) continue;
                    if (wholes[doc].FirstOrDefault(w => Regex.IsMatch(name, $@"\b{Regex.Escape(w.Sample)}\b")) is { } whole0) g = whole0.Gpt;
                    if (S(d, "from") is null && S(d, "to") is null) { waiting.Add((name, g.Value, f.PageNo, f.Confidence == "high", chk is not null, part)); continue; }   // a certificate: joined below
                    if (ToMetres(S(d, "interval_unit")) is not { } k || Num(S(d, "from")) is not { } a || Num(S(d, "to")) is not { } b || b <= a) continue;
                    var hole = AtHole(name); if (hole.Re is null) hole = AtHole(Regex.Match(note, @"\b(hole|ddh)\b.{0,25}", RegexOptions.IgnoreCase).Value);
                    if (hole.Re is null) continue;
                    stretch.AddRange(SampleNos(name, hole.Name).Select(no => (no, hole.Name, Math.Round(a * k, 2), Math.Round(b * k, 2))));
                    if (wholes[doc].FirstOrDefault(w => Regex.IsMatch(name, $@"\b{Regex.Escape(w.Sample)}\b")) is { } whole) g = whole.Gpt;
                    placed++;
                    if (!byHole.TryGetValue(hole.Name, out var list)) byHole[hole.Name] = list = [];
                    list.Add(new Row(a * k, b * k, g.Value, f.PageNo, f.Confidence == "high", chk is not null, part));
                }
            }
            // certificates: a sample number given one hole and one stretch by the readings above (a number seen at two stretches is not used)
            var bySample = stretch.GroupBy(x => x.No).Where(g => g.Select(x => (x.Hole, x.From, x.To)).Distinct().Count() == 1).ToDictionary(g => g.Key, g => g.First());
            foreach (var w in waiting)
            {
                var hits = SampleNos(w.Name, "").Where(bySample.ContainsKey).Select(n => bySample[n]).DistinctBy(x => (x.Hole, x.From, x.To)).ToList();
                if (hits.Count != 1) continue;
                var h = hits[0]; joined++; placed++;
                if (!byHole.TryGetValue(h.Hole, out var list)) byHole[h.Hole] = list = [];
                list.Add(new Row(h.From, h.To, w.G, w.Page, w.High, w.Checked, w.Part));
            }
            foreach (var (name, all) in byHole)
            {
                // lengths read as gold: a hole where the value keeps equalling the sample's length is not used
                if (all.Count(r => r.G > 0 && Math.Abs(r.G - r.Len) < .006) is >= 3 and var same && same * 4 >= all.Count(r => r.G > 0)) continue;
                // one figure per stretch: the first printed, not the highest
                var rows = all.OrderBy(r => r.Part).ThenBy(r => r.Page).GroupBy(r => (Math.Round(r.From, 1), Math.Round(r.To, 1))).Select(g => g.First()).OrderBy(r => r.From).ThenBy(r => r.To).ToList();
                // a longer stretch with shorter ones inside it is an average of them
                var single = rows.Where(r => r.Len <= MaxSample && !rows.Any(o => o != r && o.From >= r.From - .02 && o.To <= r.To + .02 && o.Len < r.Len - .02)).ToList();
                Hole? top = null; var at = holes.First(h => h.Name == name);
                void Try(double from, double to, double gm, (int Page, int Part) pg, bool printed, bool cut, bool ok)
                { if (gm > (top?.Gm ?? -1)) top = new Hole { Name = name, Report = rep.Key, Lat = at.Lat, Lon = at.Lon, From = from, To = to, Gm = gm, Gpt = gm / (to - from), Page = pg.Page, Part = pg.Part, Printed = printed, WasCut = cut, TopChecked = ok }; }
                for (int i = 0; i < single.Count; i++)
                {
                    double end = single[i].To, gm = Math.Min(single[i].G, Cut) * single[i].Len; bool cut = single[i].G > Cut; var page = (single[i].Page, single[i].Part); double peak = gm; bool ok = single[i].Checked;
                    Try(single[i].From, end, gm, page, false, cut, ok);
                    if (single[i].G < Floor) continue;
                    for (int j = i + 1; j < single.Count && single[j].From <= end + .06; j++)
                    {
                        if (single[j].From < end - .06) continue;   // overlaps what is already counted
                        if (single[j].G < Floor) break;
                        double piece = Math.Min(single[j].G, Cut) * single[j].Len; if (piece > peak) { peak = piece; page = (single[j].Page, single[j].Part); ok = single[j].Checked; }
                        gm += piece; end = single[j].To; cut |= single[j].G > Cut; Try(single[i].From, end, gm, page, false, cut, ok);
                    }
                }
                foreach (var r in rows.Where(r => r.High && r.G >= Floor && r.Len > 0 && r.Len <= MaxAverage && !single.Contains(r)))
                {
                    var under = single.Where(s => s.To > r.From + .02 && s.From < r.To - .02).Sum(s => Math.Min(s.To, r.To) - Math.Max(s.From, r.From));
                    if (under < .5 * r.Len) Try(r.From, r.To, Math.Min(r.G, Cut) * r.Len, (r.Page, r.Part), r.Len > MaxSample, r.G > Cut, r.Checked);
                }
                if (top is null) continue;
                top.Samples = rows.Count; top.Gm = Math.Round(top.Gm, 2); top.Gpt = Math.Round(top.Gpt, 2); top.From = Math.Round(top.From, 2); top.To = Math.Round(top.To, 2);
                found.Add(top);
            }
        }
        return (found, $"{gold:N0} gold readings in {ids.Count:N0} reports; {placed:N0} tied to a mapped drill hole with depths ({joined:N0} of them lab results placed by sample number), in {found.Count:N0} holes");
    }
}
