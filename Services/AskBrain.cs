using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;
using OreBrain.Data;

namespace OreBrain.Services;

/// <summary>
/// "Ask the Brain" on /map, the free half (2026-12-19): reads a typed question into filters with plain rules (no AI, no cost) and answers with
/// rows from our own tables, each with its source. GET /api/ask?q=… for the highlight set that is on.
/// It always says how it read the question and which words it did NOT use, so it can't quietly answer something else.
/// Test readings (Facts.IsTest) are never used here, and a private person's name can't be searched or shown (PublicGeo.IsCompany).
/// </summary>
public static class AskBrain
{
    public enum Kind { Showings, Holes, Reports, Assays, Deals, Claims }
    public const int MaxRows = 40, MaxPoints = 1500;
    const double DrilledM = 500;
    const string MlasUrl = "https://www.lioapplications.lrc.gov.on.ca/MLAS/Index.html";

    public sealed record Source(string Label, string? Href, string? Report = null, int? Page = null);
    public sealed record Row(string Title, string Line, double? Lat, double? Lon, double? Km, string? Near, Source Src);
    public sealed record Answer(string Headline, List<string> Read, List<string> Unused, List<string> Notes, int Total, List<Row> Rows, List<double[]> Points);

    sealed record Ground(string Name, Geometry Shape);
    sealed class Place { public string Label = ""; public List<Ground> Grounds = []; public string? Township; public string[]? Districts; public bool Own; }
    sealed record Hit(double Km, string Near);
    sealed record Words(string[] Metals, string[] Townships, string[] Districts, Dictionary<string, List<(string Id, int Rank)>> Names, DateTime At);
    static Words? _words;
    static (Dictionary<(int, int), List<(double Lat, double Lon)>> Grid, DateTime At)? _collars;   // 0.01-degree squares

    /// <summary>Is there a recorded drill hole within DrilledM? Collars are kept in memory: in SQL this took 7-13 s.</summary>
    static async Task<Func<double, double, bool>> DrilledAsync(AppDbContext db, CancellationToken ct)
    {
        if (_collars is not { } c || c.At < DateTime.UtcNow.AddHours(-6))
        {
            var grid = new Dictionary<(int, int), List<(double, double)>>();
            foreach (var h in await db.DrillHoles.AsNoTracking().Select(h => new { h.Lat, h.Lon }).ToListAsync(ct))
                (grid.TryGetValue(Sq(h.Lat, h.Lon), out var l) ? l : grid[Sq(h.Lat, h.Lon)] = []).Add((h.Lat, h.Lon));
            _collars = c = (grid, DateTime.UtcNow);
        }
        return (lat, lon) =>
        {
            var (a, b) = Sq(lat, lon); var kx = 111320 * Math.Cos(lat * Math.PI / 180);
            for (var i = a - 1; i <= a + 1; i++) for (var j = b - 1; j <= b + 1; j++)   // a square is over 600 m wide anywhere in Ontario
                if (c.Grid.TryGetValue((i, j), out var l) && l.Any(h => Math.Pow((h.Lat - lat) * 111200, 2) + Math.Pow((h.Lon - lon) * kx, 2) <= DrilledM * DrilledM)) return true;
            return false;
        };
        static (int, int) Sq(double lat, double lon) => ((int)Math.Floor(lat * 100), (int)Math.Floor(lon * 100));
    }

    /// <summary>The question: what has been used is blanked out, what is left at the end is reported.</summary>
    sealed class Text(string q)
    {
        public readonly string Raw = q;
        readonly char[] _left = q.ToLowerInvariant().ToCharArray();
        public string Left => new(_left);
        public void Use(int at, int len) { for (var i = at; i < at + len && i < _left.Length; i++) _left[i] = ' '; }
        public Match? Take(string rx) { var m = Regex.Match(Left, rx); if (!m.Success) return null; Use(m.Index, m.Length); return m; }
        public bool Has(string rx) => Take(rx) is not null;
    }

    static readonly (string Word, string[] Tokens)[] Aliases =
    [
        ("au", ["Gold"]), ("ag", ["Silver"]), ("cu", ["Copper"]), ("ni", ["Nickel"]), ("zn", ["Zinc"]), ("pb", ["Lead"]), ("li", ["Lithium"]), ("moly", ["Molybdenum"]),
        ("pges?|pgms?|platinum[- ]group(?: elements| metals)?", ["Platinum Group Elements", "Platinum", "Palladium"]),
    ];
    // words that carry no filter; "not", "without", "or" and the like are left out on purpose, so they show up as unused
    static readonly HashSet<string> Filler = ("a an the all any every show me us find list give tell what which where is are was were be been has have had do does did that this these those there with and of in on at to from " +
        "for by near nearby around close closest nearest next beside within inside our ours my we i you can could please how many much number count known public record records recorded ground land property properties area areas " +
        "place places site sites hole holes yet ever it its their they some km m metres meters township townships twp district camp ontario province metal metals project find finds located work happened done").Split(' ').ToHashSet();

    static async Task<Words> WordsAsync(AppDbContext db, CancellationToken ct)
    {
        if (_words is { } w && w.At > DateTime.UtcNow.AddHours(-6)) return w;
        var metals = (await db.MdiOccurrences.AsNoTracking().Where(m => m.Primary != null).Select(m => m.Primary!).Distinct().ToListAsync(ct))
            .Concat(await db.AssessmentFiles.AsNoTracking().Where(a => a.Commodities != null).Select(a => a.Commodities!).Distinct().ToListAsync(ct))
            .SelectMany(x => x.Split(',')).Select(x => x.Trim()).Where(x => x.Length > 2).Distinct().OrderByDescending(x => x.Length).ToArray();
        var townships = (await db.MdiOccurrences.AsNoTracking().Where(m => m.Township != null).Select(m => m.Township!).Distinct().ToListAsync(ct))
            .Concat(await db.AssessmentFiles.AsNoTracking().Where(m => m.Township != null).Select(m => m.Township!).Distinct().ToListAsync(ct))
            .Concat(await db.DrillHoles.AsNoTracking().Where(m => m.Township != null).Select(m => m.Township!).Distinct().ToListAsync(ct))
            .Select(x => x.Trim().ToLowerInvariant()).Distinct().OrderByDescending(x => x.Length).ToArray();
        var districts = await db.MdiOccurrences.AsNoTracking().Where(m => m.District != null).Select(m => m.District!).Distinct().ToArrayAsync(ct);
        var names = new Dictionary<string, List<(string, int)>>();
        foreach (var m in await db.MdiOccurrences.AsNoTracking().Select(m => new { m.MdiId, m.Name, m.AllNames, m.Status }).ToListAsync(ct))
            foreach (var n in ((m.AllNames ?? "") + "," + m.Name).Split(',').Select(x => x.Trim().ToLowerInvariant()).Where(x => x.Length > 3).Distinct())
                (names.TryGetValue(n, out var l) ? l : names[n] = []).Add((m.MdiId, Rank(m.Status)));
        return _words = new(metals, townships, districts, names, DateTime.UtcNow);
    }

    static int Rank(string? s) => s switch
    { "Producing Mine" => 0, "Past Producing Mine" => 1, "Past Producing Mine (Low Tonnage)" => 2, "Deposit" => 3, "Prospect" => 4, "Occurrence" => 5, "Discretionary Occurrence" => 6, _ => 7 };
    static string N(int n, string one, string many) => $"{n.ToString("N0", CultureInfo.InvariantCulture)} {(n == 1 ? one : many)}";
    static string Join(params string?[] p) => string.Join(" · ", p.Where(x => !string.IsNullOrWhiteSpace(x)));
    static string Title(string s) => Regex.Replace(CultureInfo.InvariantCulture.TextInfo.ToTitleCase(s), @"\bMc([a-z])", m => "Mc" + m.Groups[1].Value.ToUpperInvariant());
    static string Bare(string metal) => Regex.Replace(metal, @"\s*\(.*", "");
    static string? Tw(string? t) => t is null ? null : Regex.IsMatch(t, @"\b(Area|Lots?|Lake|Reserve|Island|\d+)$", RegexOptions.IgnoreCase) ? t : t + " township";

    /// <summary>The names a property can be called by: the part before "(", and that without its general words ("Thierry copper project" = "thierry").</summary>
    static IEnumerable<string> Called(string name)
    {
        foreach (var a in Regex.Split(name.ToLowerInvariant(), @"[()]").Select(x => Regex.Replace(x, @"^\s*(with the|with|the)\s+", "").Trim()).Where(x => x.Length > 3 && !x.Contains("legacy")))
        {
            yield return a;
            var s = Regex.Replace(Regex.Replace(a, @"\b(gold|copper|lithium|silver|nickel|project|property|district|ground|land|package|tailings|mine)\b", " "), @"\s+", " ").Trim();
            if (s.Length > 3 && s != a) yield return s;
        }
    }

    // Ontario towns a question may measure from (2026-12-25, partner run-through: "within 5 km of Kirkland Lake" was dropped). Town centres,
    // about right to a kilometre; the answer says it measures from the centre. A town named like a metal (Cobalt) counts only after near / around / from.
    static readonly Dictionary<string, (double Lat, double Lon)> Towns = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Kirkland Lake"] = (48.153, -80.033), ["Swastika"] = (48.110, -80.104), ["Larder Lake"] = (48.100, -79.632), ["Virginiatown"] = (48.130, -79.581),
        ["Timmins"] = (48.476, -81.331), ["South Porcupine"] = (48.471, -81.211), ["Matheson"] = (48.534, -80.464), ["Iroquois Falls"] = (48.767, -80.683),
        ["Cochrane"] = (49.064, -81.024), ["Englehart"] = (47.825, -79.871), ["Earlton"] = (47.711, -79.818), ["New Liskeard"] = (47.509, -79.673),
        ["Haileybury"] = (47.446, -79.638), ["Cobalt"] = (47.395, -79.686), ["Elk Lake"] = (47.732, -80.333), ["Matachewan"] = (47.937, -80.647),
        ["Gowganda"] = (47.651, -80.769), ["Gogama"] = (47.667, -81.717), ["Sudbury"] = (46.492, -80.993), ["North Bay"] = (46.309, -79.461),
        ["Elliot Lake"] = (46.383, -82.650), ["Sault Ste. Marie"] = (46.522, -84.346), ["Wawa"] = (47.994, -84.774), ["Chapleau"] = (47.841, -83.404),
        ["Marathon"] = (48.721, -86.379), ["Geraldton"] = (49.723, -86.950), ["Beardmore"] = (49.600, -87.950), ["Thunder Bay"] = (48.381, -89.248),
        ["Atikokan"] = (48.757, -91.621), ["Fort Frances"] = (48.609, -93.402), ["Dryden"] = (49.783, -92.833), ["Kenora"] = (49.767, -94.489),
        ["Red Lake"] = (51.017, -93.827), ["Balmertown"] = (51.043, -93.741), ["Pickle Lake"] = (51.473, -90.187), ["Hearst"] = (49.687, -83.667),
        ["Kapuskasing"] = (49.417, -82.433),
    };

    static async Task<Place?> PlaceAsync(AppDbContext db, Text t, HighlightSet set, List<HighlightProperty> own, Words w, List<string> notes, CancellationToken ct, bool measure = false)
    {
        // a township said outright ("McGarry township") wins over a property with the same name
        foreach (var tw in w.Townships)
            if (t.Has($@"\b{Regex.Escape(tw)}\s+(township|twp)\b")) return new() { Township = tw, Label = $"in {Title(tw)} township" };
        foreach (var (p, n) in own.SelectMany(p => Called(p.Name).Select(n => (p, n))).OrderByDescending(x => x.n.Length))
        {
            if (!t.Has($@"\b{Regex.Escape(n)}\b(\s+(property|project|ground|mine)\b)?")) continue;
            if (p.Outline is { IsEmpty: false } o) return new() { Label = p.Name, Grounds = [new(p.Name, o)], Own = true };
            return new() { Label = p.Name };
        }
        if (t.Has($@"\b(our|my)\s+(own\s+)?(ground|land|propert(y|ies)|claims?|leases?|projects?)\b|\b(our|ours|us)\b|\b{Regex.Escape(set.Name.ToLowerInvariant())}(['’]s)?(\s+(ground|land|propert(y|ies)|claims?))?\b"))
            return new() { Label = $"{set.Name}'s ground", Own = true, Grounds = own.Where(p => p.Outline is { IsEmpty: false }).Select(p => new Ground(p.Name, p.Outline!)).ToList() };

        // any other place must follow a place word, so "best showings" doesn't mean Best township
        foreach (Match m in Regex.Matches(t.Left, @"\b(?:in|near|around|at|on|of|from|to|beside|the)\s+(?=\S)"))
        {
            var from = m.Index + m.Length;
            var nearWord = Regex.IsMatch(m.Value, @"^(near|around|from|beside)\b");
            // a town: before a district or township of the same name when the question measures from it ("within 5 km of Kirkland Lake",
            // "near Timmins"), else after them ("in the Kirkland Lake camp" stays the district); one named like a metal only after near / around / from
            Place? TownAt(string s, bool first)
            {
                if (first != (measure || nearWord) || !Towns.TryGetValue(s, out var town)) return null;
                if (w.Metals.Any(x => Bare(x).Equals(s, StringComparison.OrdinalIgnoreCase)) && !nearWord) return null;
                t.Use(from, s.Length); t.Take(@"\btown(site)?\b");
                var name = Towns.Keys.First(k => k.Equals(s, StringComparison.OrdinalIgnoreCase));
                notes.Add($"Distances from {name} are measured from the town centre.");
                return new() { Label = name, Grounds = [new(name, new Point(town.Lon, town.Lat) { SRID = 4326 })] };
            }
            foreach (var e in Regex.Matches(t.Left[from..], @"[\w.'’#&-]+").Take(6).Select(x => x.Index + x.Length).Reverse())
            {
                var s = t.Left.Substring(from, e).Trim().TrimEnd('.', '?');
                if (s.Length < 3 || s.Contains("  ") || Filler.Contains(s)) continue;
                if (TownAt(s, true) is { } tq) return tq;
                var ds = w.Districts.Where(d => d.Equals(s, StringComparison.OrdinalIgnoreCase) || d.StartsWith(s + " ", StringComparison.OrdinalIgnoreCase)).ToArray();
                if (ds.Length > 0) { t.Use(from, e); t.Take(@"\b(district|area|camp)\b"); return new() { Districts = ds, Label = $"in the province's {string.Join(" and ", ds)} district" }; }
                if (w.Townships.Contains(s)) { t.Use(from, e); return new() { Township = s, Label = $"in {Title(s)} township" }; }
                if (TownAt(s, false) is { } tp) return tp;
                var bare = Regex.Replace(s, @"\s+(mine|showing|deposit|prospect|occurrence)$", "");
                if (w.Metals.Any(x => Bare(x).Equals(bare, StringComparison.OrdinalIgnoreCase))) continue;
                if (!w.Names.TryGetValue(s, out var ids) && !w.Names.TryGetValue(bare, out ids)) continue;
                t.Use(from, e);
                var id = ids.OrderBy(x => x.Rank).First().Id; var at = await db.MdiOccurrences.AsNoTracking().FirstAsync(x => x.MdiId == id, ct);
                if (ids.Count > 1) notes.Add($"{ids.Count} places in the mineral inventory are called \"{bare}\". This uses the {at.Status?.ToLowerInvariant()} in {at.Township} ({at.MdiId}).");
                return new() { Label = $"{at.Name} ({at.Status?.ToLowerInvariant()}, {at.Township})", Grounds = at.Shape is null ? [] : [new(at.Name ?? id, at.Shape)] };
            }
        }
        return null;
    }

    public static async Task<Answer> AskAsync(AppDbContext db, HighlightSet set, string question, string root, CancellationToken ct = default, bool useTests = false)
    {
        var w = await WordsAsync(db, ct); var t = new Text(question); List<string> read = [], notes = [], unused = [];
        var own = await db.HighlightProperties.AsNoTracking().Where(p => p.SetId == set.Id && !p.IsNeighbour).OrderBy(p => p.SortOrder).ToListAsync(ct);
        List<string> Rest() => Regex.Matches(t.Left, @"[\w'’.&#/-]+").Select(x => x.Value.Trim('.', '\'', '’', '-')).Where(x => x.Length > 0 && !Filler.Contains(x)).Distinct().ToList();

        // ---------------- read the question ----------------
        bool? drilled = t.Has(@"\b(that\s+)?(were|was|have|has|had)?\s*(never|not)\s+(yet\s+)?(been\s+)?drilled\b|\bundrilled\b|\b(with\s+)?(no|without)(\s+any)?\s+(drill\s*holes?|drilling|holes)\b") ? false
            : t.Has(@"\b(that\s+)?(were|was|have been|has been|already)\s+drilled\b") ? true : null;
        // hole length before distance ("longer than 500 m")
        double? minLen = null, maxLen = null, km = null;
        if (t.Take(@"\b(longer|deeper|more|greater|over|at least)\s*(than\s+)?(\d[\d,]*(?:\.\d+)?)\s*(m|metres?|meters?|ft|feet)\b") is { } lm) minLen = Metres(lm);
        if (t.Take(@"\b(shorter|shallower|less|under)\s*(than\s+)?(\d[\d,]*(?:\.\d+)?)\s*(m|metres?|meters?|ft|feet)\b") is { } sm) maxLen = Metres(sm);
        if (t.Take(@"\b(within\s+|up to\s+)?(\d[\d,]*(?:\.\d+)?)\s*(km|kms|kilomet(?:re|er)s?|miles?|mi|m|metres?|meters?)\b") is { } dm)   // ("of" / "from" after it stay: the place reading needs one before a town or name)
            km = Num(dm.Groups[2].Value) * (dm.Groups[3].Value is var u && u.StartsWith("mi") ? 1.609344 : u.StartsWith('k') ? 1 : 0.001);
        int? days = null;   // time still to come: claims only
        if (t.Take(@"\b(in\s+|within\s+|over\s+)?(the\s+)?(next|coming)\s+(\d+\s+|few\s+)?(day|week|month|year)s?\b") is { } nm)
            days = (int.TryParse(nm.Groups[4].Value.Trim(), out var dn) ? dn : nm.Groups[4].Success ? 3 : 1) * (nm.Groups[5].Value switch { "day" => 1, "week" => 7, "month" => 31, _ => 365 });
        int? y1 = null, y2 = null;
        if (t.Take(@"\b(?:(?:between|from)\s+)?(1[89]\d\d|20\d\d)\s*(?:and|to|-|–)\s*(1[89]\d\d|20\d\d)\b") is { } yb)
        { y1 = int.Parse(yb.Groups[1].Value); y2 = int.Parse(yb.Groups[2].Value); if (y1 > y2) (y1, y2) = (y2, y1); }
        else if (t.Take(@"\b(?:in\s+|during\s+|from\s+)?(?:the\s+)?((?:1[89]|20)\d0)['’]?s\b") is { } yd) { y1 = int.Parse(yd.Groups[1].Value); y2 = y1 + 9; }
        else if (t.Take(@"\b(?:in\s+|over\s+)?(?:the\s+)?(?:last|past)\s+(\d{1,3})\s+years?\b") is { } yl) y1 = DateTime.Now.Year - int.Parse(yl.Groups[1].Value);
        else
        {
            if (t.Take(@"\bsince\s+(1[89]\d\d|20\d\d)\b") is { } ys) y1 = int.Parse(ys.Groups[1].Value);
            if (t.Take(@"\bafter\s+(1[89]\d\d|20\d\d)\b") is { } ya) y1 = int.Parse(ya.Groups[1].Value) + 1;
            if (t.Take(@"\b(before|until)\s+(1[89]\d\d|20\d\d)\b") is { } yu) y2 = int.Parse(yu.Groups[2].Value) - (yu.Groups[1].Value == "before" ? 1 : 0);
            if (y1 is null && y2 is null && t.Take(@"\b(?:in\s+)?(1[89]\d\d|20\d\d)\b") is { } yi) y1 = y2 = int.Parse(yi.Groups[1].Value);
        }
        var due = t.Has(@"\b(that\s+)?(are\s+)?(coming\s+)?(due|expir(e|es|ing|y)|lapse|lapsing|renewals?)\b");
        var claimWord = Regex.IsMatch(t.Left, @"\b(claims?|leases?|tenure)\b");
        var small = t.Has(@"\bsmall(er)?\s+(holders?|owners?|compan(y|ies))\b");
        var open = t.Has(@"\bopen\s+(ground|land|cells?|to stake|for staking)\b|\b(available|free)\s+(ground|land|to stake)\b|\b(to|can)\s+stake\b|\bstaking\b");
        var deals = t.Has(@"\b(next\s+)?(deals?|targets?)\b|\bwho\s+(holds|owns)\b|\bto\s+(buy|option)\b|\bholders?\b") || small || open;
        var place = await PlaceAsync(db, t, set, own, w, notes, ct, km is not null);
        Kind? kind = deals ? Kind.Deals : due || (claimWord && place?.Own == true) ? Kind.Claims : null;
        if (kind is not null) t.Take(@"\b(mining\s+)?(claims?|leases?|tenure)\b");

        string? work = null;
        if (kind is null)
        {
            if (t.Has(@"\b(assays?|grades?|intercepts?|intersections?|gold results?)\b")) kind = Kind.Assays;
            else if (Regex.IsMatch(t.Left, @"\b(reports?|surveys?|files?|geophysic\w*|geochem\w*|soil|prospecting|airborne|mapping)\b"))
            {
                kind = Kind.Reports;
                work = t.Has(@"\bairborne(\s+geophysic\w*)?\b") ? "Airborne Geophysics" : t.Has(@"\bground\s+geophysic\w*\b") ? "Ground Geophysics" : t.Has(@"\bgeophysic\w*\b") ? "Geophysics"
                    : t.Has(@"\b(geochem\w*|soil(\s+sampl\w*)?)\b") ? "Geochemistry" : t.Has(@"\bprospecting\b") ? "Prospecting" : t.Has(@"\b(geolog\w*\s+)?mapping\b") ? "Geology" : t.Has(@"\bdrill(ing)?\b") ? "Drilling" : null;
                while (t.Has(@"\b(assessment|reports?|surveys?|files?)\b")) { }
            }
            else if (t.Has(@"\b(diamond\s+)?drill\s*holes?\b|\bholes?\b|\bdrilling\b")) { kind = Kind.Holes; t.Take(@"\bdrilled\b"); }
        }
        string[]? status = null; string? stage = null;
        if (kind is null)
        {
            string[] past = ["Past Producing Mine", "Past Producing Mine (Low Tonnage)"];
            if (t.Has(@"\bpast[- ]produc\w*(\s+mines?)?\b|\b(old|former|closed|historic(al)?)\s+mines?\b")) (status, stage) = (past, "Past producing mines");
            else if (t.Has(@"\b(active|producing|operating|working)\s+mines?\b")) (status, stage) = (["Producing Mine"], "Producing mines");
            else if (t.Has(@"\bmines?\b")) (status, stage) = (["Producing Mine", .. past], "Mines, producing and past");
            else if (t.Has(@"\bdeposits?\b")) (status, stage) = (["Deposit"], "Deposits");
            else if (t.Has(@"\bprospects?\b")) (status, stage) = (["Prospect"], "Prospects");
            else if (t.Has(@"\b(mineral\s+)?(showings?|occurrences?)\b")) (status, stage) = (["Occurrence", "Discretionary Occurrence", "Prospect", "Deposit"], "Showings, prospects and deposits (not mines)");
            if (stage is not null) kind = Kind.Showings;
        }
        string? company = null;   // before the metals, so "Bear Lake Gold" stays a name
        if (kind is Kind.Holes or Kind.Reports)
            foreach (Match m in Regex.Matches(t.Raw, @"\b(?:by|for|from|did|of)\s+((?:[A-Z][\w&'’.-]*\s?){1,6})"))
            {
                var g = m.Groups[1]; var c = g.Value.Trim().TrimEnd('.', '?');
                if (c.Length < 3 || t.Left.Substring(g.Index, c.Length) != c.ToLowerInvariant()) continue;   // already used for something else
                if (w.Metals.Any(x => Bare(x).Equals(c, StringComparison.OrdinalIgnoreCase))) continue;   // "reports of Gold"
                company = c; t.Use(g.Index, c.Length); break;
            }
        List<string> found = [];   // metals, in the province's own words
        foreach (var (word, tokens) in Aliases) if (t.Has($@"\b({word})\b")) found.AddRange(tokens);
        foreach (var bare in w.Metals.Select(m => Bare(m).ToLowerInvariant()).Distinct())
            if (bare.Length > 2 && t.Has($@"\b{Regex.Escape(bare)}s?\b")) found.AddRange(w.Metals.Where(x => Bare(x).Equals(bare, StringComparison.OrdinalIgnoreCase)));
        var metals = found.Distinct().ToArray(); var any = metals.Length > 0;
        var sort = t.Has(@"\b(longest|deepest)\b") ? "long" : t.Has(@"\b(newest|latest|most recent|recent)\b") ? "new" : t.Has(@"\b(oldest|earliest)\b") ? "old" : null;
        if (kind == Kind.Assays) t.Take(@"\b(best|highest|top)\b");
        if (kind is null && sort == "long") kind = Kind.Holes;
        string? name = null;
        if (kind is null && !any && place is null)
        {
            // nothing recognised: look the words up as a name, else say so
            if (Rest() is { Count: > 0 and <= 5 } words) { name = string.Join(" ", words); foreach (var r in words) t.Take($@"(?<!\w){Regex.Escape(r)}(?!\w)"); }
            else return new("I couldn't turn that into a search.", [], Rest(), ["Try a metal, a place, a distance or a year: \"gold showings within 5 km of our ground that were never drilled\"."], 0, [], []);
        }
        kind ??= Kind.Showings;
        if (Regex.Match(t.Left, @"\b(not|no|without|except|excluding|excludes?|other than|isn['’]?t|aren['’]?t|don['’]?t|doesn['’]?t)\b") is { Success: true } no)
            return new($"I can't leave things out yet, so I haven't answered.", [], [no.Value], ["The one \"not\" I understand is \"never drilled\". Ask for what you do want, like \"copper showings near Shebandowan\"."], 0, [], []);

        // ---------------- say how it was read ----------------
        read.Add(kind switch
        {
            Kind.Showings => stage ?? "Mines and showings", Kind.Holes => "Drill holes", Kind.Reports => work is null ? "Assessment reports" : $"{work} reports",
            Kind.Assays => "Gold assays read from reports", Kind.Claims => "Claims and leases on your properties", _ => "Deal list",
        });
        if (open) read.Add("open to stake"); if (small) read.Add("small holders"); if (name is not null) read.Add($"named \"{name}\"");
        if (any && kind is Kind.Showings or Kind.Holes or Kind.Reports && any) read.Add(string.Join(" or ", metals.Select(Bare).Distinct()));
        var around = place?.Grounds.Count > 0;
        if (place is not null)
        {
            if (around && kind != Kind.Claims) { km ??= 5; read.Add($"within {km:0.##} km of {place.Label}"); }
            else read.Add(place.Label);
            if (around && kind == Kind.Claims && km is not null) unused.Add("the distance (this looks at your own claims)");
        }
        if (km is not null && !around) unused.Add("the distance (no place to measure from)");
        if (company is not null) read.Add($"company name has \"{company}\"");
        if (y1 is not null || y2 is not null)
        {
            if (kind is Kind.Holes or Kind.Reports) read.Add(y1 == y2 ? $"in {y1}" : y2 is null ? $"{y1} or later" : y1 is null ? $"{y2} or earlier" : $"{y1} to {y2}");
            else unused.Add("the year (only drill holes and reports have one)");
        }
        if (kind == Kind.Holes) { if (minLen is not null) read.Add($"at least {minLen:0} m long"); if (maxLen is not null) read.Add($"at most {maxLen:0} m long"); }
        else if (minLen is not null || maxLen is not null) unused.Add("the length (only drill holes have one)");
        if (drilled is { } dd)
        {
            if (kind == Kind.Showings) read.Add(dd ? $"a recorded drill hole within {DrilledM:0} m" : $"no recorded drill hole within {DrilledM:0} m");
            else if (!dd) unused.Add("never drilled (only showings can be checked for that)");
        }
        if (sort is not null)
        {
            if (kind == Kind.Holes || (kind == Kind.Reports && sort != "long")) read.Add(sort == "long" ? "longest first" : sort == "new" ? "newest first" : "oldest first");
            else unused.Add("the sort order");
        }
        if (kind is Kind.Deals or Kind.Assays && metals.Any(m => m != "Gold")) unused.Add("the metal (gold only here)");
        if (kind == Kind.Claims && any) unused.Add("the metal (claims have none recorded)");
        if (days is not null && kind != Kind.Claims) unused.Add("the time ahead (only your own claims can be checked for that)");
        unused.AddRange(Rest());
        if (place is not null && !around && place.Township is null && place.Districts is null)
            return new($"{place.Label} has no outline on the map yet, so it can't be searched around.", read, unused, notes, 0, [], []);

        Answer Done(string head, int total, IEnumerable<Row> rows, IEnumerable<double[]> pts) => new(head, read, unused, notes, total, rows.ToList(), pts.Take(MaxPoints).ToList());
        // nearest property for every row of q within km: a lat/lon box first (indexed), then the true distance on the ground
        async Task<Dictionary<TKey, Hit>> NearAsync<TKey>(Func<Envelope, Geometry, double, IQueryable<KeyValuePair<TKey, double>>> find) where TKey : notnull
        {
            var near = new Dictionary<TKey, Hit>();
            foreach (var g in place!.Grounds)
            {
                var (box, m) = Box(g.Shape, km!.Value);
                foreach (var (id, dist) in await find(box, g.Shape, m).ToListAsync(ct))
                    if (!near.TryGetValue(id, out var o) || o.Km > dist / 1000) near[id] = new(dist / 1000, g.Name);
            }
            return near;
        }
        var tw1 = place?.Township; var ds1 = place?.Districts;

        // ---------------- the searches ----------------
        if (kind == Kind.Showings)
        {
            var q = db.MdiOccurrences.AsNoTracking().Where(m => m.Shape != null);
            if (status is not null) q = q.Where(m => status.Contains(m.Status));
            if (any) { q = q.Where(m => metals.Any(x => (", " + m.Primary + ", ").Contains(", " + x + ", "))); notes.Add("Counted by the main metals in the province's record, not the minor ones."); }
            if (name is not null) q = q.Where(m => m.AllNames!.Contains(name) || m.Name!.Contains(name) || m.MdiId == name);
            if (tw1 is not null) q = q.Where(m => m.Township == tw1);
            if (ds1 is not null) q = q.Where(m => ds1.Contains(m.District));
            if (drilled == false)
            {
                notes.Add("\"Never drilled\" means the province's drill-hole database has no hole that close. Older or unfiled holes can be missing, so check before relying on it.");
            }
            var near = around ? await NearAsync((b, s, lim) => q.Where(m => m.Lon >= b.MinX && m.Lon <= b.MaxX && m.Lat >= b.MinY && m.Lat <= b.MaxY && m.Shape!.Distance(s) <= lim)
                .Select(m => new KeyValuePair<string, double>(m.MdiId, m.Shape!.Distance(s)))) : null;
            var keys = near?.Keys.ToArray();
            var all = await (keys is null ? q : db.MdiOccurrences.AsNoTracking().Where(m => keys.Contains(m.MdiId))).Select(m => new { m.MdiId, m.Name, m.Status, m.Primary, m.Township, m.Lat, m.Lon, m.InfoLink }).ToListAsync(ct);
            if (drilled is { } want) { var isDrilled = await DrilledAsync(db, ct); all = all.Where(m => isDrilled(m.Lat, m.Lon) == want).ToList(); }
            all = (near is null ? all.OrderBy(m => Rank(m.Status)).ThenBy(m => m.Name) : all.OrderBy(m => near[m.MdiId].Km).ThenBy(m => Rank(m.Status))).ToList();
            return Done(all.Count == 0 ? "Nothing in the province's mineral inventory matches." : $"{N(all.Count, "place", "places")} in the province's mineral inventory {(all.Count == 1 ? "matches" : "match")}.", all.Count,
                all.Take(MaxRows).Select(m => new Row(m.Name ?? m.MdiId, Join(m.Status, m.Primary, Tw(m.Township)), m.Lat, m.Lon, near?[m.MdiId].Km, near?[m.MdiId].Near, new("Mineral inventory " + m.MdiId, m.InfoLink))),
                all.Select(m => new[] { m.Lat, m.Lon }));
        }
        if (kind == Kind.Holes)
        {
            var q = db.DrillHoles.AsNoTracking().Where(m => m.Shape != null);
            if (any) { q = q.Where(m => metals.Any(x => (", " + m.Elements + ", ").Contains(", " + x + ", "))); notes.Add("Most drill-hole records don't say which metals were assayed. Those holes are not counted here."); }
            if (tw1 is not null) q = q.Where(m => m.Township == tw1);
            if (ds1 is not null) q = q.Where(m => ds1.Contains(m.District));
            if (y1 is { } a1) q = q.Where(m => m.Year >= a1);
            if (y2 is { } a2) q = q.Where(m => m.Year <= a2);
            if (minLen is { } l1) q = q.Where(m => m.LengthM >= l1);
            if (maxLen is { } l2) q = q.Where(m => m.LengthM <= l2);
            if (company is not null) q = q.Where(m => m.Company!.Contains(company));
            var near = around ? await NearAsync((b, s, lim) => q.Where(m => m.Lon >= b.MinX && m.Lon <= b.MaxX && m.Lat >= b.MinY && m.Lat <= b.MaxY && m.Shape!.Distance(s) <= lim)
                .Select(m => new KeyValuePair<int, double>(m.Id, m.Shape!.Distance(s)))) : null;
            var keys = near?.Keys.ToArray();
            var slim = await (keys is null ? q : db.DrillHoles.AsNoTracking().Where(m => keys.Contains(m.Id))).Select(m => new { m.Id, m.Company, m.Year, m.LengthM, m.Lat, m.Lon }).ToListAsync(ct);
            if (company is not null) slim = slim.Where(m => PublicGeo.Firms(m.Company)?.Contains(company, StringComparison.OrdinalIgnoreCase) == true).ToList();   // never a way to look up a person
            slim = (sort == "long" ? slim.OrderByDescending(m => m.LengthM ?? -1) : sort == "old" ? slim.OrderBy(m => m.Year ?? 9999)
                : sort == "new" || near is null ? slim.OrderByDescending(m => m.Year ?? 0) : slim.OrderBy(m => near[m.Id].Km)).ThenBy(m => m.Id).ToList();
            var top = slim.Take(MaxRows).Select(m => m.Id).ToArray(); var full = await db.DrillHoles.AsNoTracking().Where(m => top.Contains(m.Id)).ToDictionaryAsync(m => m.Id, ct);
            if (slim.Count == 0 && company is not null) notes.Add("Company names are matched as filed. Holes filed under a person's name can't be searched by that name.");
            return Done(slim.Count == 0 ? "No drill hole in the province's database matches."
                : $"{N(slim.Count, "drill hole", "drill holes")} in the province's database {(slim.Count == 1 ? "matches" : "match")}{(slim.Max(m => m.LengthM) is { } mx ? $". The longest is {mx.ToString("N0", CultureInfo.InvariantCulture)} m." : ".")}", slim.Count,
                top.Select(i => full[i]).Select(h => new Row("Hole " + (h.CompanyHoleId ?? h.Id.ToString()),
                    Join(h.Year?.ToString(), h.LengthM is { } l ? $"{l:0} m" : "length not recorded", PublicGeo.Firms(h.Company), h.Elements is null ? null : "assayed: " + h.Elements, Tw(h.Township)),
                    h.Lat, h.Lon, near?[h.Id].Km, near?[h.Id].Near, new(h.TechId is null ? "Drill-hole record" : "Report " + h.TechId, h.InfoLink, h.TechId))),
                slim.Select(m => new[] { m.Lat, m.Lon }));
        }
        if (kind is Kind.Reports or Kind.Assays)
        {
            var q = db.AssessmentFiles.AsNoTracking().Where(m => m.Shape != null);
            if (kind == Kind.Reports && any) { q = q.Where(m => metals.Any(x => (", " + m.Commodities + ", ").Contains(", " + x + ", "))); notes.Add("Most report records don't list a metal. Those reports are not counted here."); }
            if (work is not null) q = q.Where(m => m.WorkGroup!.Contains(work));
            if (tw1 is not null) q = q.Where(m => m.Township == tw1);
            if (ds1 is not null) q = q.Where(m => ds1.Contains(m.District));
            if (kind == Kind.Reports && y1 is { } a1) q = q.Where(m => (m.YearTo ?? m.YearFrom) >= a1);
            if (kind == Kind.Reports && y2 is { } a2) q = q.Where(m => (m.YearFrom ?? m.YearTo) <= a2);
            if (company is not null) q = q.Where(m => m.PerformedFor!.Contains(company));
            if (kind == Kind.Assays)
            {
                // AI readings are IsTest; the ones a second reading matched (checked-values.json) are used too, as on the property card outside Development
                // the reports that may answer, worked out first from SourceDocs (1.1 M Facts rows: an EXISTS or DISTINCT over them timed out)
                var allowed = (await db.SourceDocs.Where(d => useTests || !d.IsTest).Select(d => d.TechId).Distinct().ToListAsync(ct))
                    .Concat((await PropertyFacts.ChecksAsync(root, ct)).Where(c => c.Drop is null).Select(c => c.Report)).Distinct().ToArray();
                q = q.Where(m => allowed.Contains(m.TechId));
            }
            var near = around ? await NearAsync((b, s, lim) => q.Where(m => m.MaxLon >= b.MinX && m.MinLon <= b.MaxX && m.MaxLat >= b.MinY && m.MinLat <= b.MaxY && m.Shape!.Distance(s) <= lim)
                .Select(m => new KeyValuePair<int, double>(m.Id, m.Shape!.Distance(s)))) : null;
            var keys = near?.Keys.ToArray();
            var slim = await (keys is null ? q : db.AssessmentFiles.AsNoTracking().Where(m => keys.Contains(m.Id)))
                .Select(m => new { m.Id, m.TechId, m.PerformedFor, Year = m.YearTo ?? m.YearFrom, Lat = (m.MinLat + m.MaxLat) / 2, Lon = (m.MinLon + m.MaxLon) / 2 }).ToListAsync(ct);
            if (company is not null) slim = slim.Where(m => PublicGeo.Firms(m.PerformedFor)?.Contains(company, StringComparison.OrdinalIgnoreCase) == true).ToList();
            slim = slim.OrderBy(m => near?[m.Id].Km ?? 0).DistinctBy(m => m.TechId).ToList();   // one report can have several work areas
            if (kind == Kind.Assays) return await AssaysAsync(slim.ToDictionary(m => m.TechId, m => (m.Lat, m.Lon, Near: near?[m.Id]), StringComparer.OrdinalIgnoreCase));
            slim = (sort == "old" ? slim.OrderBy(m => m.Year ?? 9999) : sort == "new" || near is null ? slim.OrderByDescending(m => m.Year ?? 0) : slim.OrderBy(m => near[m.Id].Km).ThenByDescending(m => m.Year ?? 0)).ToList();
            var top = slim.Take(MaxRows).ToList(); var ids = top.Select(m => m.Id).ToArray(); var full = await db.AssessmentFiles.AsNoTracking().Where(m => ids.Contains(m.Id)).ToDictionaryAsync(m => m.Id, ct);
            return Done(slim.Count == 0 ? "No assessment report in the province's index matches." : $"{N(slim.Count, "assessment report", "assessment reports")} in the province's index {(slim.Count == 1 ? "matches" : "match")}.", slim.Count,
                top.Select(x => (S: x, A: full[x.Id])).Select(x => new Row(x.A.Property ?? "Report " + x.A.TechId,
                    Join(x.S.Year?.ToString(), x.A.WorkGroup, x.A.Commodities, PublicGeo.Firms(x.A.PerformedFor) is { } firm ? "for " + firm : null, Tw(x.A.Township)),
                    x.S.Lat, x.S.Lon, near?[x.S.Id].Km, near?[x.S.Id].Near, new("Report " + x.A.TechId, x.A.InfoLink, x.A.TechId))),
                slim.Select(m => new[] { m.Lat, m.Lon }));
        }
        if (kind == Kind.Claims)
        {
            days ??= due ? 365 : null; if (days is { } dy) read.Add($"due within {dy} days");
            if (place is not null && !around) unused.Add("the place (only your own properties can be checked)");
            var names = around ? place!.Grounds.Select(g => g.Name).ToArray() : own.Select(p => p.Name).ToArray();
            var list = await (from c in db.HighlightClaims.AsNoTracking() join m in db.MlasTenures.AsNoTracking() on c.Number equals m.TenureId
                              where c.Property!.SetId == set.Id && names.Contains(c.Property.Name)
                              select new { c.Property.Name, m.TenureId, m.Kind, m.DueDate, m.Township, m.AreaHa, m.Outline, m.PulledUtc }).ToListAsync(ct);
            if (list.Count > 0) notes.Add($"Claims last read from the province on {list.Min(x => x.PulledUtc).ToLocalTime():yyyy-MM-dd}. Check MLAS before acting on a date.");
            if (days is { } d1)
            {
                var blank = list.Count(x => x.DueDate is null); var end = DateTime.Now.AddDays(d1).ToString("yyyy-MM-dd");
                if (blank > 0) notes.Add($"{N(blank, "piece has", "pieces have")} no due date in the province's data (patents, mostly) and can't be checked.");
                list = list.Where(x => x.DueDate is not null && string.CompareOrdinal(x.DueDate, end) <= 0).ToList();
            }
            list = list.OrderBy(x => x.DueDate ?? "9999").ThenBy(x => x.TenureId).ToList();
            return Done(list.Count == 0 ? "None of your claims or leases match." : $"{N(list.Count, "of your claims and leases matches", "of your claims and leases match")}{(list[0].DueDate is { } fd ? $". The first is due {fd}." : ".")}", list.Count,
                list.Take(MaxRows).Select(x => new Row($"{Title(x.Kind)} {x.TenureId}", Join(x.DueDate is null ? "no due date recorded" : "due " + x.DueDate, x.Name, Tw(x.Township), x.AreaHa is { } h ? $"{h:0.#} ha" : null),
                    x.Outline?.Centroid.Y, x.Outline?.Centroid.X, null, null, new("Ontario MLAS", MlasUrl))),
                list.Where(x => x.Outline is not null).Select(x => new[] { x.Outline!.Centroid.Y, x.Outline.Centroid.X }));
        }

        // the deal list
        if (await db.DealRuns.AsNoTracking().Where(r => r.Current).OrderByDescending(r => r.Id).FirstOrDefaultAsync(ct) is not { } run) return Done("The deal list hasn't been built yet.", 0, [], []);
        var blocks = (await Deals.RankAsync(db, run.Id, set.Id, ct)).Select((r, i) => (R: r, No: i + 1)).ToList();
        if (open) blocks = blocks.Where(x => x.R.T.Open).ToList();
        if (small) blocks = blocks.Where(x => x.R.Small).ToList();
        if (due) { blocks = blocks.Where(x => x.R.DueSoon > 0).ToList(); read.Add("claims due within 6 months"); }
        if (tw1 is not null) blocks = blocks.Where(x => string.Equals(x.R.T.Township, tw1, StringComparison.OrdinalIgnoreCase)).ToList();
        if (ds1 is not null) unused.Add("the district (name a township or one of your properties)");
        var far = around ? blocks.ToDictionary(x => x.No, x => place!.Grounds.Select(g => new Hit(Km(g.Shape, x.R.T.Shape!), g.Name)).MinBy(h => h.Km)!) : null;
        if (far is not null)
        {
            var closest = blocks.Count > 0 ? blocks.MinBy(x => far[x.No].Km) : default;
            blocks = blocks.Where(x => far[x.No].Km <= km).ToList();
            if (blocks.Count == 0 && closest.R is not null) notes.Add($"The closest is #{closest.No}, {far[closest.No].Km:0.#} km from {far[closest.No].Near}.");
        }
        notes.Add($"First draft: the Ontario part of the Abitibi belt only (Timmins to Kirkland Lake and Larder Lake), claims read {run.CreatedUtc.ToLocalTime():yyyy-MM-dd}. It lists promising ground only, not every claim, and it is a screening list, not advice or a title search. Holders with 300 or more claims are left out.");
        return Done(blocks.Count == 0 ? "Nothing on the deal list matches." : $"{N(blocks.Count, "block on the deal list matches", "blocks on the deal list match")}.", blocks.Count,
            blocks.Take(MaxRows).Select(x => new Row($"#{x.No} {(x.R.T.Open ? "Open ground" : x.R.T.Holder)}",
                Join($"score {x.R.Score:0.#}", Tw(x.R.T.Township), $"{x.R.T.Ha} ha", x.R.FirstDue is null ? null : "first due " + x.R.FirstDue),
                x.R.T.Lat, x.R.T.Lon, far?[x.No].Km ?? x.R.NearKm, far?[x.No].Near ?? x.R.NearName, new("Ontario MLAS and the first-draft heat map", MlasUrl))),
            blocks.Select(x => new[] { x.R.T.Lat, x.R.T.Lon }));

        async Task<Answer> AssaysAsync(Dictionary<string, (double Lat, double Lon, Hit? Near)> files)
        {
            // same rules as the property card (PropertyFacts): no held reports, and Sonnet's reading of a page wins
            var held = Path.Combine(root, "App_Data", "held-reports.txt");
            if (!File.Exists(held)) files.Clear(); else foreach (var h in await File.ReadAllLinesAsync(held, ct)) files.Remove(h.Trim());
            var ids = files.Keys.ToArray();
            var checks = await PropertyFacts.ChecksAsync(root, ct); await PropertyFacts.RunsAsync(db, ct);
            var checkedIds = checks.Where(c => c.Drop is null).Select(c => c.Report).Distinct().ToArray();
            var facts = await db.Facts.AsNoTracking().Where(f => f.Kind == "assay" && ids.Contains(f.SourceDoc.TechId) && (useTests || !f.IsTest || checkedIds.Contains(f.SourceDoc.TechId)))
                .Select(f => new { f.SourceDoc.TechId, f.PageNo, f.Name, f.Data, f.Confidence, f.Model, f.Run, f.IsTest }).ToListAsync(ct);
            static string? S(JsonElement e, string k) => e.TryGetProperty(k, out var v) && v.ValueKind != JsonValueKind.Null ? v.ToString() : null;
            var rows = facts.GroupBy(f => (f.TechId, f.PageNo)).SelectMany(g => { var b = PropertyFacts.Pick(g.Select(x => (x.Model, x.Run, x.Name, x.Data)), g.Key.TechId, g.Key.PageNo, checks); return g.Where(x => x.Model == b.Model && x.Run == b.Run); })
                .Select(f => (F: f, D: JsonDocument.Parse(f.Data).RootElement)).Where(x => (S(x.D, "element") ?? "").ToLowerInvariant() is "au" or "gold")
                // card rules: no lab standards, no sludge; a test reading only when its second read matched (never one marked drop); corrections and plain names from the check
                .Where(x => !PropertyFacts.LabStandardNote().IsMatch(S(x.D, "note") ?? "") && !PropertyFacts.LabStandardName().IsMatch(x.F.Name ?? "")
                    && !PropertyFacts.Sludge().IsMatch(x.F.Name ?? "") && !PropertyFacts.Sludge().IsMatch(S(x.D, "note") ?? ""))
                .Select(x => (x.F, x.D, C: checks.FirstOrDefault(c => c.Report == x.F.TechId && c.Page == x.F.PageNo && c.Name == x.F.Name && c.Was == S(x.D, "value"))))
                .Where(x => x.C?.Drop is null && (useTests || !x.F.IsTest || x.C is not null))
                .Select(x => (x.F, x.D, x.C, G: PropertyFacts.Gpt(x.C?.Value ?? S(x.D, "value"), x.C?.Unit ?? S(x.D, "unit")))).Where(x => x.G > 0).OrderByDescending(x => x.G).ToList();
            read.Add("highest first");
            notes.Add(rows.Count == 0 ? "The reports are still being read, so there are no finished assay readings to search yet." : "Read from the reports by AI; only figures that a second AI reading of the same page matched are shown, and no person has checked them yet. Historical assessment data, not NI 43-101 resources. Open the page before relying on a number.");
            return Done(rows.Count == 0 ? "No gold assays to show yet." : $"{N(rows.Count, "gold assay", "gold assays")} read from {N(rows.Select(x => x.F.TechId).Distinct().Count(), "report", "reports")}.", rows.Count,
                rows.Take(MaxRows).Select(x => (x, P: files[x.F.TechId])).Select(y => new Row($"{y.x.C?.Value ?? S(y.x.D, "value")} {y.x.C?.Unit ?? S(y.x.D, "unit")} gold",
                    Join($"about {y.x.G:0.##} g/t", y.x.C?.Show ?? y.x.F.Name, y.x.F.Confidence is null or "high" ? null : y.x.F.Confidence + " confidence"), y.P.Lat, y.P.Lon, y.P.Near?.Km, y.P.Near?.Near,
                    new($"Report {y.x.F.TechId}, p. {y.x.F.PageNo}", null, y.x.F.TechId, y.x.F.PageNo))),
                rows.Select(x => files[x.F.TechId]).DistinctBy(p => (p.Lat, p.Lon)).Select(p => new[] { p.Lat, p.Lon }));
        }
    }

    static double Num(string s) => double.Parse(s.Replace(",", ""), CultureInfo.InvariantCulture);
    static double Metres(Match m) => Num(m.Groups[3].Value) * (m.Groups[4].Value[0] == 'f' ? 0.3048 : 1);
    /// <summary>A lat/lon box round the ground with room for km, and the limit in metres (1 m when it must be on the ground).</summary>
    static (Envelope B, double M) Box(Geometry g, double km)
    {
        var b = g.EnvelopeInternal.Copy();
        b.ExpandBy(km / (111.32 * Math.Cos(b.MaxY * Math.PI / 180)) * 1.03 + 0.001, km / 111.0 * 1.03 + 0.001);
        return (b, Math.Max(1, km * 1000));
    }
    /// <summary>Kilometres between two shapes on a flat local grid: well within 1% at these distances.</summary>
    static double Km(Geometry a, Geometry b)
    {
        var flat = new NetTopologySuite.Geometries.Utilities.AffineTransformation(111.32 * Math.Cos(b.Centroid.Y * Math.PI / 180), 0, 0, 0, 111.2, 0);
        return flat.Transform(a).Distance(flat.Transform(b));
    }

    public static void Map(WebApplication app)
    {
        // load the place, metal and drill-hole lists in the background at start-up, so the first question isn't slow
        app.Lifetime.ApplicationStarted.Register(() => _ = Task.Run(async () =>
        {
            try { using var scope = app.Services.CreateScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>(); await WordsAsync(db, default); await DrilledAsync(db, default); }
            catch (Exception e) { app.Logger.LogWarning(e, "Ask the Brain: lists not loaded at start-up; the first question will load them"); }
        }));
        app.MapGet("/api/ask", async (string? q, HttpContext h, AppDbContext db) =>
        {
            h.Response.Headers.CacheControl = "private, no-store";
            q = q?.Trim();
            if (string.IsNullOrEmpty(q) || q.Length > 300) return Results.BadRequest(new { error = "Type a question of up to 300 characters." });
            if (await HighlightSets.CurrentAsync(h, db) is not { } set) return Results.NotFound();
            return Results.Json(await AskAsync(db, set, q, app.Environment.ContentRootPath, h.RequestAborted));
        }).RequireAuthorization("DataRoom");
    }
}
