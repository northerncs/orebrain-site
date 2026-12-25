using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using OreBrain.Data;

namespace OreBrain.Services;

/// <summary>
/// Gold down the holes of one property (property packs stage 2, 2026-12-23): every gold sample read from the reports of the property's recorded
/// holes, placed by depth along the hole's straight path (the 3D view's own rule: length, dip 1-90 and a bearing, never underground holes).
/// Same rules as the grading table's GradeWidth and the property card (PropertyFacts), copied here, not changed there:
///  * reports in App_Data/held-reports.txt are never used, and without that file nothing is;
///  * the hole name must match a collar the province lists for the same report (one place only);
///  * a from-to depth, a gold value and a known unit; not low confidence; no lab standards, concentrates, sludge, quoted, rechecked or doubtful
///    figures; nothing on the card-exclusions list; hand-checked corrections (checked-values.json) and whole-sample results are used;
///  * one reading per page (Sonnet's, newest run; a reading with depths beats one without), one figure per stretch (the first printed),
///    a longer stretch with shorter ones inside it is an average and is left out; a hole whose "gold" keeps equalling the sample length is left out;
///  * PropertyFacts.CheckedOnly (always on a server): only values read a second time off their page. Test readings are AI reads, never NI 43-101.
/// Values are shown as read (not cut); the 3D colours stop at 10 g/t.
/// </summary>
public static partial class PackGold
{
    public const int NearM = 500;
    public sealed record Sample(double From, double To, double Gpt, string Report, int Page, bool Checked);
    public sealed record GoldHole(int Id, string Name, double Lat, double Lon, double Length, double Az, double Dip, List<Sample> Samples, int Out = 0);

    [GeneratedRegex(@"concentrate|mill test|bulk sample|sludge|quoted|doubt|\btill\b|not gold|proposed|duplicate of|check assay|re-?check|re-?assay|nugget|equivalent|\bcut\b.*average", RegexOptions.IgnoreCase)] private static partial Regex Unfit();

    sealed record Fact(int PageNo, string? Name, string? Confidence);

    /// <summary>Lab sample numbers in a reading's name (4+ digits, an optional letter prefix), not the hole's own name.</summary>
    static IEnumerable<string> SampleNos(string name, string hole)
    {
        var own = Regex.Replace(hole.ToUpperInvariant(), "[^A-Z0-9]", "");
        return Regex.Matches(name.ToUpperInvariant(), @"(?<![A-Z0-9.\-])[A-Z]{0,3}\d{4,}[A-Z]?(?![A-Z0-9])").Select(m => m.Value).Where(v => v != own && !own.EndsWith(v)).Distinct();
    }

    static string? S(JsonElement e, string k) => e.TryGetProperty(k, out var v) && v.ValueKind != JsonValueKind.Null ? v.ToString() : null;
    static double? Num(string? s) => double.TryParse(s, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite, CultureInfo.InvariantCulture, out var v) ? v : null;
    static double? ToMetres(string? unit)
    {
        var u = (unit ?? "").Trim().ToLowerInvariant();
        return u.StartsWith("ft") || u.StartsWith("feet") || u is "'" or "f" or "p" ? .3048 : u is "m" or "metres" or "meters" || u.StartsWith("m ") ? 1 : null;
    }

    /// <param name="holes">the property's recorded holes (DrillHoles rows inside the outline)</param>
    public static async Task<(List<GoldHole> Holes, string Note)> ReadAsync(AppDbContext db, IWebHostEnvironment web, List<DrillHole> holes, CancellationToken ct = default)
        => await ReadAsync(db, web, holes, null, null, ct);

    /// <param name="why">when given, counts why readings were left out (Admin diagnosis), with up to 30 unmatched hole names per report</param>
    public static async Task<(List<GoldHole> Holes, string Note)> ReadAsync(AppDbContext db, IWebHostEnvironment web, List<DrillHole> holes, Dictionary<string, object>? why, NetTopologySuite.Geometries.Geometry? outline, CancellationToken ct = default)
    {
        var tally = new Dictionary<string, int>(); var lost = new Dictionary<string, HashSet<string>>();
        void W(string k) { if (why is not null) tally[k] = tally.GetValueOrDefault(k) + 1; }
        var heldFile = Path.Combine(web.ContentRootPath, "App_Data", "held-reports.txt");
        if (!File.Exists(heldFile)) return ([], "No gold shown: the held-reports list is missing on this server.");
        var held = (await File.ReadAllLinesAsync(heldFile, ct)).Select(x => x.Trim()).Where(x => x.Length > 0 && x[0] != '#').ToHashSet(StringComparer.OrdinalIgnoreCase);
        async Task<T[]> SeedAsync<T>(string f) { var p = Path.Combine(web.ContentRootPath, "Data", "Seed", f); return File.Exists(p) ? JsonSerializer.Deserialize<T[]>(await File.ReadAllTextAsync(p, ct), PropertyFacts.Web) ?? [] : []; }
        var checks = (await SeedAsync<PropertyFacts.Checked>("checked-values.json")).GroupBy(c => (c.Report, c.Page, c.Name, c.Was)).ToDictionary(g => g.Key, g => g.First());
        var wholes = (await SeedAsync<PropertyFacts.Whole>("whole-sample-assays.json")).ToLookup(w => w.Report);
        var skips = (await SeedAsync<PropertyFacts.Exclusion>("card-exclusions.json")).ToLookup(o => o.Report);

        var reports = holes.Where(h => h.TechId != null && !held.Contains(h.TechId)).Select(h => h.TechId!).Distinct().ToList();
        if (reports.Count == 0) return ([], "None of these holes' reports has been read yet.");
        // the same reports' other collars up to NearM outside the ground: angled holes from next door often drill under it, and their gold is
        // read in these reports. Shown with how far outside the collar is, never as this ground's own.
        var outM = new Dictionary<int, int>();
        if (outline is not null)
        {
            var ids = holes.Select(h => h.Id).ToHashSet();
            var mates = await db.DrillHoles.AsNoTracking().Where(x => x.TechId != null && reports.Contains(x.TechId) && x.Shape != null && x.Shape.Distance(outline) <= NearM)
                .Select(x => new { H = x, D = x.Shape!.Distance(outline) }).ToListAsync(ct);
            foreach (var m in mates.Where(m => !ids.Contains(m.H.Id))) { outM[m.H.Id] = (int)Math.Round(m.D); holes.Add(m.H); }
        }
        await PropertyFacts.RunsAsync(db, ct);
        const bool tests = true;   // AI readings are IsTest: with CheckedOnly only checked ones pass below; without it (Development, or a Data:Unverified login) all, labelled
        var facts = (await db.Facts.AsNoTracking().Where(f => f.Kind == "assay" && reports.Contains(f.SourceDoc.TechId) && (tests || !f.IsTest))
            .Select(f => new { f.SourceDoc.TechId, f.PageNo, f.Name, f.Data, f.Confidence, f.Model, f.Run }).ToListAsync(ct)).ToLookup(f => f.TechId);

        var found = new List<GoldHole>(); int read = 0, placed = 0, noPath = 0, joined = 0, metric = 0, crossed = 0;
        // a hole a report names but the province filed under another report on the same ground: only a whole name (letters and digits, 5+ characters)
        // that is one collar on the whole property, written out in full in the reading (not part of a longer name)
        var fullNames = holes.Where(h => h.CompanyHoleId != null).GroupBy(h => Regex.Replace(h.CompanyHoleId!.ToUpperInvariant(), "[^A-Z0-9]", ""))
            .Where(g => g.Key.Length >= 5 && g.Key.Any(char.IsLetter) && g.Key.Any(char.IsDigit))
            .Where(g => g.All(x => Math.Abs(x.Lat - g.First().Lat) < .0003 && Math.Abs(x.Lon - g.First().Lon) < .0004))
            .Select(g => (H: g.First(), Re: new Regex($@"(?<![A-Za-z0-9]){string.Join(@"[\s.\-_]*", Regex.Matches(g.First().CompanyHoleId!, "[A-Za-z]+|[0-9]+").Select(m => m.Value))}(?![A-Za-z0-9])", RegexOptions.IgnoreCase))).ToList();
        DrillHole? Elsewhere(string s) => fullNames.Where(w => w.Re.IsMatch(s)).Select(w => w.H).ToList() is [var one] ? one : null;
        foreach (var rep in reports)
        {
            if (!facts[rep].Any()) continue;
            // one collar per name; the province sometimes lists the same hole twice (same spot, same length): that is still one hole
            var named = holes.Where(h => h.TechId == rep && h.CompanyHoleId != null).GroupBy(h => h.CompanyHoleId!.Trim().ToUpperInvariant())
                .Where(g => g.All(x => Math.Abs(x.Lat - g.First().Lat) < .0003 && Math.Abs(x.Lon - g.First().Lon) < .0004 && Math.Abs((x.LengthM ?? 0) - (g.First().LengthM ?? 0)) < 1.5))
                .Select(g => (H: g.First(), Re: PropertyFacts.HoleIn(g.Key))).Where(x => x.Re is not null).OrderByDescending(x => x.H.CompanyHoleId!.Length).ToList();
            if (named.Count == 0) { W("report has no usable hole names"); continue; }
            (DrillHole H, Regex? Re) At(string s) => named.FirstOrDefault(h => h.Re!.Match(s) is { Success: true } m && !(m.Length > 3 && m.Value.All(char.IsDigit)));
            // modern logs often print depths with no unit: metres when the report is from 1980 on (or a 2000s file number) and none of its gold readings is in feet
            var year = holes.Where(h => h.TechId == rep).Max(h => h.Year);
            var picked = new List<(Fact F, JsonElement D, string Name, string Note, string Raw)>();
            foreach (var page in facts[rep].GroupBy(f => f.PageNo).OrderBy(g => g.Key))
            {
                static bool Placed(string data) { var e = JsonDocument.Parse(data).RootElement; return (S(e, "element") ?? "").ToLowerInvariant() is "au" or "gold" && S(e, "from") is not null && S(e, "to") is not null; }
                var best = page.GroupBy(x => (x.Model, x.Run)).OrderByDescending(g => g.Any(x => Placed(x.Data))).ThenByDescending(g => g.Key.Model == "sonnet")
                    .ThenByDescending(g => PropertyFacts.RunAge(g.Key.Run)).First().First();
                foreach (var f in page.Where(x => x.Model == best.Model && x.Run == best.Run))
                {
                    var d = JsonDocument.Parse(f.Data).RootElement;
                    if ((S(d, "element") ?? "").ToLowerInvariant() is not ("au" or "gold")) continue;
                    picked.Add((new Fact(f.PageNo, f.Name, f.Confidence), d, (f.Name ?? S(d, "hole_or_sample") ?? "").Replace('#', ' '), S(d, "note") ?? "", S(d, "value") ?? ""));
                }
            }
            var modern = rep.StartsWith("2000") || year >= 1980;
            var feetPages = picked.Where(x => ToMetres(S(x.D, "interval_unit")) == .3048).Select(x => x.F.PageNo).ToHashSet();

            var direct = new List<(DrillHole H, Sample S, string Name)>(); var waiting = new List<(string Name, double Gpt, int Page, bool Chk)>();
            foreach (var (f, d, name, note, raw) in picked)
            {
                read++;
                if (f.Confidence is not ("high" or "medium")) { W("low confidence"); continue; }
                if (PropertyFacts.LabStandardNote().IsMatch(note) || PropertyFacts.LabStandardName().IsMatch(name)) { W("lab standard"); continue; }
                if (Unfit().IsMatch(note) || Unfit().IsMatch(name)) { W("unfit (check assay, sludge, quoted...)"); continue; }
                if (skips[rep].Any(o => o.Sample is not null ? name.Contains(o.Sample) : f.PageNo >= o.From && f.PageNo <= o.To)) { W("card exclusion"); continue; }
                var chk = checks.GetValueOrDefault((rep, f.PageNo, f.Name ?? S(d, "hole_or_sample") ?? "", raw));
                if (chk?.Drop is not null || (PropertyFacts.CheckedOnly && chk is null)) { W("not checked / dropped by a check"); continue; }
                double? g = Regex.IsMatch(raw, @"^\s*(<|nil\b|tr\b|trace|n\.?d)", RegexOptions.IgnoreCase) ? 0 : PropertyFacts.Gpt(chk?.Value ?? raw, chk?.Unit ?? S(d, "unit"));
                if (g is null) { W("gold value or unit unreadable"); continue; }
                if (wholes[rep].FirstOrDefault(w => Regex.IsMatch(name, $@"\b{Regex.Escape(w.Sample)}\b")) is { } whole) g = whole.Gpt;
                if (Num(S(d, "from")) is not { } a || Num(S(d, "to")) is not { } b)
                {   // a lab certificate: sample number and gold, no depth; its depth may be on the log page under the same sample number (joined below)
                    waiting.Add((name, g.Value, f.PageNo, chk is not null));
                    if (why is not null) { var key = "nodepth " + rep; if (!lost.TryGetValue(key, out var ls)) lost[key] = ls = []; if (ls.Count < 6) ls.Add($"p{f.PageNo} {name} | {note}"); }
                    continue;
                }
                if (b <= a) { W("depths back to front"); continue; }
                var unit = S(d, "interval_unit");
                var k = ToMetres(unit) ?? (string.IsNullOrWhiteSpace(unit) && modern && !feetPages.Contains(f.PageNo) ? 1.0 : null);
                if (k is null) { W("depth unit unknown"); W("unit: " + (unit ?? "(none)") + " " + rep); continue; }
                if (ToMetres(unit) is null) metric++;
                var hole = At(name); if (hole.Re is null) hole = At(Regex.Match(note, @"\b(hole|ddh)\b.{0,25}", RegexOptions.IgnoreCase).Value);
                if (hole.Re is null && Elsewhere(name) is { } other) { hole = (other, null); crossed++; }
                if (hole.H is null) { W("hole name matches no collar"); if (why is not null) { if (!lost.TryGetValue(rep, out var ls)) lost[rep] = ls = []; if (ls.Count < 30) ls.Add(name); } continue; }
                direct.Add((hole.H, new Sample(Math.Round(a * k.Value, 2), Math.Round(b * k.Value, 2), Math.Round(g.Value, 3), rep, f.PageNo, chk is not null), name));
            }
            // sample number -> one hole and stretch, from the readings that have both; a number seen at two different stretches is not used
            var bySample = direct.SelectMany(x => SampleNos(x.Name, x.H.CompanyHoleId!).Select(n => (n, x.H, x.S))).GroupBy(x => x.n)
                .Where(g => g.Select(x => (x.H.Id, x.S.From, x.S.To)).Distinct().Count() == 1).ToDictionary(g => g.Key, g => g.First());
            var byHole = new Dictionary<int, List<Sample>>();
            foreach (var (h, smp, _) in direct) { placed++; if (!byHole.TryGetValue(h.Id, out var list)) byHole[h.Id] = list = []; list.Add(smp); }
            foreach (var (name, gpt, page, chk) in waiting)
            {
                var hits = SampleNos(name, "").Where(bySample.ContainsKey).Select(n => bySample[n]).DistinctBy(x => (x.H.Id, x.S.From, x.S.To)).ToList();
                if (hits.Count != 1) { W(hits.Count == 0 ? "no from-to depth" : "sample number at two depths"); continue; }
                var (_, h, at) = hits[0]; joined++; placed++;
                if (!byHole.TryGetValue(h.Id, out var list)) byHole[h.Id] = list = [];
                list.Add(at with { Gpt = Math.Round(gpt, 3), Page = page, Checked = chk });   // after the log's own reading: the log's stretch wins a tie below
            }
            foreach (var (id, all) in byHole)
            {
                if (all.Count(r => r.Gpt > 0 && Math.Abs(r.Gpt - (r.To - r.From)) < .006) is >= 3 and var same && same * 4 >= all.Count(r => r.Gpt > 0)) { W("hole whose gold equals length (rows)"); tally["hole whose gold equals length (rows)"] = tally.GetValueOrDefault("hole whose gold equals length (rows)") + all.Count - 1; continue; }
                var rows = all.GroupBy(r => (Math.Round(r.From, 1), Math.Round(r.To, 1))).Select(g => g.First()).OrderBy(r => r.From).ThenBy(r => r.To).ToList();
                rows = rows.Where(r => !rows.Any(o => !ReferenceEquals(o, r) && o.From >= r.From - .02 && o.To <= r.To + .02 && o.To - o.From < r.To - r.From - .02)).ToList();
                var h = holes.First(x => x.Id == id);
                // the 3D view's path rule (Terrain.cs): length, dip 1-90, a bearing unless vertical, not underground
                double? dip = h.Dip is { } dd && Math.Abs(dd) is >= 1 and <= 90 ? Math.Abs(dd) : null;
                double? az = h.Azimuth is >= 0 and <= 360 ? h.Azimuth : null;
                var under = h.HoleType?.StartsWith("Underground", StringComparison.OrdinalIgnoreCase) == true;
                if (under || h.LengthM is not (> 0 and < 6000) || dip is null || (az is null && dip < 89.5)) { noPath++; if (why is not null) tally["hole has no path (rows)"] = tally.GetValueOrDefault("hole has no path (rows)") + rows.Count; continue; }
                var len = h.LengthM.Value;
                var before = rows.Count; rows = rows.Where(r => r.From < len + 1).ToList();
                if (why is not null && before > rows.Count) tally["past the hole's end (rows)"] = tally.GetValueOrDefault("past the hole's end (rows)") + before - rows.Count;   // past the recorded end: the length or the depth was misread
                if (rows.Count > 0) found.Add(new GoldHole(h.Id, h.CompanyHoleId!.Trim(), h.Lat, h.Lon, len, az ?? 0, dip.Value, rows, outM.GetValueOrDefault(h.Id)));
            }
        }
        var n = found.Sum(x => x.Samples.Count);
        var outside = found.Count(x => x.Out > 0);
        if (why is not null) { why["read"] = read; why["matched"] = placed; why["joined by sample number"] = joined; why["metres assumed (no unit)"] = metric; why["hole found under another report"] = crossed; why["shown"] = n; why["dropped"] = tally.OrderByDescending(x => x.Value).ToDictionary(x => x.Key, x => x.Value); why["unmatched"] = lost.ToDictionary(x => x.Key, x => x.Value); why["collars"] = holes.Where(h => lost.ContainsKey(h.TechId ?? "")).GroupBy(h => h.TechId!).ToDictionary(g => g.Key, g => g.Select(h => h.CompanyHoleId).ToList()); }
        var note2 = $"{n:N0} gold samples down {found.Count:N0} holes" + (outside > 0 ? $" ({outside} of them collared up to {NearM} m outside the ground, in the same reports)" : "") + $", from {read:N0} gold readings in {reports.Count:N0} reports" +
                    (joined > 0 ? $"; {joined:N0} lab results placed by their sample number on the drill log" : "") +
                    (noPath > 0 ? $"; {noPath} more holes have gold but no recorded direction, so it can't be placed" : "") + ".";
        return (found, note2);
    }
}
