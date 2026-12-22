using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using OreBrain.Data;
using OreBrain.Services;

namespace OreBrain.Pages.Reports;

/// <summary>/reports (2026-12-22, Graham: "search township, report name, author, company, property name and year", "to search all assessment
/// reports", "add activity", "a UTM north and easting for each report"). All 62,599 AFRI index records (AssessmentFiles) joined to what the
/// province's record pages add (AssessmentRecords: titles, authors, holders, UTM; Tools/ReadReports/fetch_afri_records.py + load_afri_records.py).
/// Every word typed in a box must appear in that field. Companies that read as a person are shown as "an individual", as on /map.</summary>
public class ReportsModel(AppDbContext db) : PageModel
{
    public const int PageSize = 50, CsvMax = 10000;
    public static readonly string[] Activities = ["Drilling", "Geochemistry", "Ground Geophysics", "Airborne Geophysics", "Geology", "Physical",
        "Prospecting", "Sampling Program", "Petrographic Work", "Remote Sensing Image", "Other"];

    [BindProperty(SupportsGet = true)] public string? Township { get; set; }
    [BindProperty(SupportsGet = true)] public string? Title { get; set; }
    [BindProperty(SupportsGet = true)] public string? Author { get; set; }
    [BindProperty(SupportsGet = true)] public string? Company { get; set; }
    [BindProperty(SupportsGet = true)] public string? Property { get; set; }
    [BindProperty(SupportsGet = true)] public int? From { get; set; }
    [BindProperty(SupportsGet = true)] public int? To { get; set; }
    [BindProperty(SupportsGet = true)] public string? Activity { get; set; }
    [BindProperty(SupportsGet = true)] public string? District { get; set; }       // the province's resident geologist district (Kirkland Lake, Timmins...)
    [BindProperty(SupportsGet = true)] public string? LandDistrict { get; set; }   // Nipissing, Timiskaming, Cochrane... (work-area centre, MLAS layer 22)
    [BindProperty(SupportsGet = true)] public string? Id { get; set; }
    [BindProperty(SupportsGet = true)] public string? Near { get; set; }   // "E N zone" or "lat, long" (Utm.Parse)
    [BindProperty(SupportsGet = true)] public double? Km { get; set; }
    /// <summary>The spot typed in Near, when it reads as one; KmUsed = the radius (0.1-50 km, 2 by default).</summary>
    public (double Lat, double Lon, string Said)? Spot => Utm.Parse(Near);
    public double KmUsed => Math.Clamp(Km ?? 2, 0.1, 50);
    [BindProperty(SupportsGet = true, Name = "p")] public int PageNo { get; set; } = 1;

    public class Row
    {
        public string TechId { get; init; } = ""; public int? YearFrom { get; init; } public int? YearTo { get; init; } public string? Titles { get; init; }
        public string? Township { get; init; } public string? District { get; init; } public string? Property { get; init; } public string? PerformedFor { get; init; }
        public string? Holders { get; init; } public string? Authors { get; init; } public string? WorkGroup { get; init; } public string? WorkType { get; init; }
        public string? InfoLink { get; init; } public int? UtmE { get; init; } public int? UtmN { get; init; } public int? UtmZone { get; init; } public bool UtmFromCentre { get; init; } public string? LandDistrict { get; init; }
        public double MinLat { get; init; } public double MaxLat { get; init; } public double MinLon { get; init; } public double MaxLon { get; init; }
        public double Lat => (MinLat + MaxLat) / 2; public double Lon => (MinLon + MaxLon) / 2;
    }

    public List<Row> Rows { get; private set; } = [];
    public List<string> Districts { get; private set; } = [];
    public List<string> LandDistricts { get; private set; } = [];
    public int Total { get; private set; }
    public int Read { get; private set; }
    public int All { get; private set; }
    public bool Searched => new[] { Township, Title, Author, Company, Property, Activity, Id, District, LandDistrict, Near }.Any(s => !string.IsNullOrWhiteSpace(s)) || From is not null || To is not null;

    public async Task OnGetAsync(CancellationToken ct)
    {
        All = await db.AssessmentFiles.CountAsync(ct);
        Districts = await db.AssessmentFiles.Where(f => f.District != null).Select(f => f.District!).Distinct().OrderBy(x => x).ToListAsync(ct);
        LandDistricts = await db.AssessmentRecords.Where(r => r.LandDistrict != null).Select(r => r.LandDistrict!).Distinct().OrderBy(x => x).ToListAsync(ct);
        Read = await db.AssessmentRecords.CountAsync(r => r.Titles != null || r.Authors != null, ct);
        var q = Query();
        Total = await q.CountAsync(ct);
        PageNo = Math.Clamp(PageNo, 1, Math.Max(1, (Total + PageSize - 1) / PageSize));
        Rows = await Order(q).Skip((PageNo - 1) * PageSize).Take(PageSize).ToListAsync(ct);
    }

    public async Task<IActionResult> OnGetCsvAsync(CancellationToken ct)
    {
        var rows = await Order(Query()).Take(CsvMax).ToListAsync(ct);
        var sb = new StringBuilder("Report,Year from,Year to,Title,Township,Geologist district,Land district,Property,Company,Authors,Activity,Work type,UTM easting,UTM northing,UTM zone,UTM from,Record page\r\n");
        static string C(object? v) { var s = v?.ToString() ?? ""; return s.IndexOfAny([',', '"', '\n', '\r']) < 0 ? s : "\"" + s.Replace("\"", "\"\"") + "\""; }
        foreach (var r in rows)
            sb.AppendJoin(',', new object?[] { r.TechId, r.YearFrom, r.YearTo, r.Titles, r.Township, r.District, r.LandDistrict, r.Property, CompanyOf(r), r.Authors,
                r.WorkGroup, r.WorkType, r.UtmE, r.UtmN, r.UtmZone, r.UtmFromCentre ? "work-area centre" : "province record", r.InfoLink }.Select(C)).Append("\r\n");
        return File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray(), "text/csv", "ore-brain-reports.csv");
    }

    /// <summary>The company to show: the business part of "performed for", else of the claim holders, else "an individual" (people are never named).</summary>
    public static string? CompanyOf(Row r) => PublicGeo.Firms(r.PerformedFor) ?? PublicGeo.Firms(r.Holders)
        ?? (r.PerformedFor is null && r.Holders is null ? null : "an individual");

    /// <summary>Newest first; with a spot, nearest work-area middle first (flat-earth distance is plenty at these sizes).</summary>
    IQueryable<Row> Order(IQueryable<Row> q)
    {
        if (Spot is not { } p) return q.OrderByDescending(r => r.YearFrom).ThenBy(r => r.TechId);
        var c = Math.Cos(p.Lat * Math.PI / 180);
        return q.OrderBy(r => ((r.MinLat + r.MaxLat) / 2 - p.Lat) * ((r.MinLat + r.MaxLat) / 2 - p.Lat)
                            + ((r.MinLon + r.MaxLon) / 2 - p.Lon) * c * (((r.MinLon + r.MaxLon) / 2 - p.Lon) * c)).ThenBy(r => r.TechId);
    }

    IQueryable<Row> Query()
    {
        var q = from f in db.AssessmentFiles.AsNoTracking()
                join r0 in db.AssessmentRecords.AsNoTracking() on f.TechId equals r0.TechId into rr
                from r in rr.DefaultIfEmpty()
                select new Row { TechId = f.TechId, YearFrom = f.YearFrom, YearTo = f.YearTo, Titles = r.Titles, Township = f.Township, District = f.District,
                    Property = f.Property, PerformedFor = f.PerformedFor, Holders = r.Holders, Authors = r.Authors, WorkGroup = f.WorkGroup, WorkType = f.WorkType,
                    InfoLink = f.InfoLink, UtmE = r.UtmE, UtmN = r.UtmN, UtmZone = r.UtmZone, UtmFromCentre = r != null && r.UtmFromCentre, LandDistrict = r.LandDistrict,
                    MinLat = f.MinLat, MaxLat = f.MaxLat, MinLon = f.MinLon, MaxLon = f.MaxLon };
        foreach (var w in Words(Id)) q = q.Where(x => EF.Functions.Like(x.TechId, w));
        foreach (var w in Words(Township)) q = q.Where(x => EF.Functions.Like(x.Township, w));
        foreach (var w in (Title ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(8)) q = q.Where(LikeAny(TitleForms(w)));
        foreach (var w in Words(Author)) q = q.Where(x => EF.Functions.Like(x.Authors, w));
        foreach (var w in Words(Property)) q = q.Where(x => EF.Functions.Like(x.Property, w));
        foreach (var w in Words(Company))
            q = q.Where(x => EF.Functions.Like(x.PerformedFor, w) || EF.Functions.Like(x.Holders, w) || EF.Functions.Like(x.Authors, w));
        if (!string.IsNullOrWhiteSpace(Activity) && Activities.Contains(Activity)) { var a = "%" + Activity + "%"; q = q.Where(x => EF.Functions.Like(x.WorkGroup, a)); }
        if (!string.IsNullOrWhiteSpace(District)) q = q.Where(x => x.District == District);
        if (!string.IsNullOrWhiteSpace(LandDistrict)) q = q.Where(x => x.LandDistrict == LandDistrict);
        if (Spot is { } sp)   // work areas that reach into the square of KmUsed round the spot
        {
            var (bs, bn, bw, be) = Utm.Box(sp.Lat, sp.Lon, KmUsed);
            q = q.Where(x => x.MinLat <= bn && x.MaxLat >= bs && x.MinLon <= be && x.MaxLon >= bw);
        }
        if (From is int y0) q = q.Where(x => (x.YearTo ?? x.YearFrom) >= y0);
        if (To is int y1) q = q.Where(x => x.YearFrom <= y1);
        return q;
    }

    /// <summary>The province writes titles in short forms ("DD RPT 12 BYSHE", "GEOPH SUR ... CL GRP ... TWP"), so a title word also matches its
    /// usual short forms; a short form of 3 letters or less must be a whole word ("DD" must not find "ADDITIONAL").</summary>
    static readonly Dictionary<string, string[]> Short = new(StringComparer.OrdinalIgnoreCase)
    {
        ["diamond"] = ["DD"], ["drilling"] = ["DD", "DRL", "DRILL"], ["drill"] = ["DD", "DRL"], ["report"] = ["RPT"], ["reports"] = ["RPT"],
        ["survey"] = ["SUR", "SURV", "SVY"], ["surveys"] = ["SUR", "SURV", "SURVS", "SVY"], ["geophysical"] = ["GEOPH", "GEOPHYS"], ["geophysics"] = ["GEOPH", "GEOPHYS"],
        ["geological"] = ["GEOL"], ["geology"] = ["GEOL"], ["geochemical"] = ["GEOCHEM"], ["geochemistry"] = ["GEOCHEM"], ["magnetic"] = ["MAG"],
        ["magnetometer"] = ["MAG"], ["electromagnetic"] = ["EM", "VLF-EM", "HLEM"], ["township"] = ["TWP"], ["claim"] = ["CL", "CLM"], ["claims"] = ["CL", "CLM", "CLS"],
        ["group"] = ["GRP"], ["mapping"] = ["MAPG"], ["sampling"] = ["SAMP"], ["prospecting"] = ["PROSP"], ["trenching"] = ["TRENCH"], ["airborne"] = ["AIRB"],
        ["induced"] = ["IP"], ["polarization"] = ["IP"], ["assessment"] = ["ASSESS"], ["property"] = ["PROP"], ["exploration"] = ["EXPL", "EXPLOR"],
    };
    static string Esc(string w) => w.Replace("[", "[[]").Replace("%", "[%]").Replace("_", "[_]");
    static IEnumerable<string> TitleForms(string word)
    {
        yield return "%" + Esc(word) + "%";
        if (!Short.TryGetValue(word, out var forms)) yield break;
        foreach (var f in forms)
            if (f.Length > 3) yield return "%" + Esc(f) + "%";
            else foreach (var p in new[] { f, f + " %", "% " + f, "% " + f + " %", "%(" + f + ")%" }) yield return Esc(p).Replace("[%]", "%");
    }
    /// <summary>x.Titles LIKE any of the patterns, as one SQL OR.</summary>
    static System.Linq.Expressions.Expression<Func<Row, bool>> LikeAny(IEnumerable<string> patterns)
    {
        var x = System.Linq.Expressions.Expression.Parameter(typeof(Row), "x");
        var field = System.Linq.Expressions.Expression.Property(x, nameof(Row.Titles));
        var like = typeof(DbFunctionsExtensions).GetMethod(nameof(DbFunctionsExtensions.Like), [typeof(DbFunctions), typeof(string), typeof(string)])!;
        System.Linq.Expressions.Expression? body = null;
        foreach (var p in patterns.Distinct())
        {
            var call = System.Linq.Expressions.Expression.Call(like, System.Linq.Expressions.Expression.Constant(EF.Functions), field, System.Linq.Expressions.Expression.Constant(p));
            body = body is null ? call : System.Linq.Expressions.Expression.OrElse(body, call);
        }
        return System.Linq.Expressions.Expression.Lambda<Func<Row, bool>>(body!, x);
    }

    /// <summary>Each word becomes a LIKE '%word%' (LIKE's own wildcards escaped), so "kirkland gold" finds "Kirkland Lake Gold Inc".</summary>
    static IEnumerable<string> Words(string? s) => (s ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(8)
        .Select(w => "%" + w.Replace("[", "[[]").Replace("%", "[%]").Replace("_", "[_]") + "%");

    public string Link(int page, string? handler = null)
    {
        var d = new Dictionary<string, string?> { ["Township"] = Township, ["Title"] = Title, ["Author"] = Author, ["Company"] = Company, ["Property"] = Property,
            ["From"] = From?.ToString(), ["To"] = To?.ToString(), ["Activity"] = Activity, ["District"] = District, ["LandDistrict"] = LandDistrict, ["Id"] = Id, ["Near"] = Near, ["Km"] = Km?.ToString(System.Globalization.CultureInfo.InvariantCulture), ["p"] = page > 1 ? page.ToString() : null, ["handler"] = handler };
        return "/reports" + Microsoft.AspNetCore.Http.QueryString.Create(d.Where(kv => !string.IsNullOrWhiteSpace(kv.Value)));
    }
}
