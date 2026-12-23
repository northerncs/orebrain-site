using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using OreBrain.Data;
using OreBrain.Services;

namespace OreBrain.Pages.Claims;

/// <summary>/claims/search (2026-12-22, Graham: "search just like [MLAS's] internal", "add district"): every claim, lease, patent and licence from
/// the last MLAS build (MlasClaims, Services/ClaimSearch.cs) by number, holder name, client number, township, districts, kind, status and dates.
/// Each word typed must appear. People are never named ("Private holder"), so a person's name finds nothing; their client number still works,
/// as on MLAS's public map.</summary>
public class ClaimSearchModel(AppDbContext db, IWebHostEnvironment env) : PageModel
{
    /// <summary>Quick rank per row (2026-12-23, Graham: "a rank my property value on each search"): the best graded MDI record within 1 km of the piece's
    /// inside point on the grading table (Grading.Places, as Rank my property uses), or null. No record name: the grading file can still hold names of people. Only for logins Rank my property is open to.
    /// The full report (/map/rank?q=TenureId) uses the piece's real outline, so it can differ.</summary>
    public sealed record QuickRank(string Grade, double Score, int Rank, int Of, double Km);
    public Dictionary<string, QuickRank?> Ranks { get; private set; } = [];
    public bool CanRank { get; private set; }

    public const int PageSize = 100, CsvMax = 20000;

    [BindProperty(SupportsGet = true)] public string? Number { get; set; }
    [BindProperty(SupportsGet = true)] public string? Holder { get; set; }
    [BindProperty(SupportsGet = true)] public string? Client { get; set; }
    [BindProperty(SupportsGet = true)] public string? Township { get; set; }
    [BindProperty(SupportsGet = true)] public string? GeoDistrict { get; set; }
    [BindProperty(SupportsGet = true)] public string? LandDistrict { get; set; }
    [BindProperty(SupportsGet = true)] public string? Division { get; set; }
    [BindProperty(SupportsGet = true)] public string? Kind { get; set; }
    [BindProperty(SupportsGet = true)] public string? Status { get; set; }
    [BindProperty(SupportsGet = true)] public DateTime? DueFrom { get; set; }
    [BindProperty(SupportsGet = true)] public DateTime? DueTo { get; set; }
    [BindProperty(SupportsGet = true)] public int? IssuedFrom { get; set; }
    [BindProperty(SupportsGet = true)] public int? IssuedTo { get; set; }
    [BindProperty(SupportsGet = true)] public string? Near { get; set; }   // "E N zone" or "lat, long" (Utm.Parse)
    [BindProperty(SupportsGet = true)] public double? Km { get; set; }
    public (double Lat, double Lon, string Said)? Spot => Utm.Parse(Near);
    public double KmUsed => Math.Clamp(Km ?? 1, 0.1, 50);
    [BindProperty(SupportsGet = true)] public string? Sort { get; set; }
    [BindProperty(SupportsGet = true, Name = "p")] public int PageNo { get; set; } = 1;

    public List<MlasClaim> Rows { get; private set; } = [];
    public bool Searched => new[] { Number, Holder, Client, Township, GeoDistrict, LandDistrict, Division, Kind, Status, Near }.Any(x => !string.IsNullOrWhiteSpace(x))
        || DueFrom is not null || DueTo is not null || IssuedFrom is not null || IssuedTo is not null;
    public int Total { get; private set; }
    public double TotalHa { get; private set; }
    public GeoSource? Built { get; private set; }
    public List<string> GeoDistricts { get; private set; } = [];
    public List<string> LandDistricts { get; private set; } = [];
    public List<string> Divisions { get; private set; } = [];
    public List<string> Statuses { get; private set; } = [];
    public static readonly string[] Kinds = ["claim", "lease", "patent", "licence"];

    public async Task OnGetAsync(CancellationToken ct)
    {
        Built = await db.GeoSources.AsNoTracking().FirstOrDefaultAsync(s => s.Key == ClaimSearch.SourceKey, ct);
        var ch = await ClaimSearch.ChoicesAsync(db, ct);
        (GeoDistricts, LandDistricts, Divisions, Statuses) = (ch.GeoDistricts, ch.LandDistricts, ch.Divisions, ch.Statuses);
        if (!Searched) { Total = 0; return; }   // nothing typed: no 434,000-row page; the note above gives the total
        var q = Query();
        Total = await q.CountAsync(ct);
        TotalHa = Total == 0 ? 0 : await q.SumAsync(c => c.Ha ?? 0, ct);
        PageNo = Math.Clamp(PageNo, 1, Math.Max(1, (Total + PageSize - 1) / PageSize));
        Rows = await Order(q).Skip((PageNo - 1) * PageSize).Take(PageSize).ToListAsync(ct);
        CanRank = RankProperty.Allowed(User, env);
        if (CanRank && Rows.Count > 0 && await Grading.LoadAsync(env) is { } book) Ranks = RankRows(Rows, book, Grading.Places(book, Grading.Current(env).Table));
    }

    static Dictionary<string, QuickRank?> RankRows(List<MlasClaim> rows, Grading.Book book, Dictionary<string, Grading.Place> places)
    {
        double s = rows.Min(r => r.Lat) - 0.01, n = rows.Max(r => r.Lat) + 0.01, w = rows.Min(r => r.Lon) - 0.015, e = rows.Max(r => r.Lon) + 0.015;
        var graded = book.Spots.Where(x => x.Lat >= s && x.Lat <= n && x.Lon >= w && x.Lon <= e && places.ContainsKey(x.Id)).Select(x => (S: x, P: places[x.Id])).ToList();
        var by = new Dictionary<string, QuickRank?>();
        foreach (var r in rows)
        {
            var k = Math.Cos(r.Lat * Math.PI / 180);
            var best = graded.Select(g => (g.S, g.P, Km: Math.Sqrt(Math.Pow((g.S.Lat - r.Lat) * 111.2, 2) + Math.Pow((g.S.Lon - r.Lon) * 111.32 * k, 2))))
                .Where(g => g.Km <= 1).OrderBy(g => g.P.Rank).FirstOrDefault();
            by[r.TenureId] = best.P is null ? null : new(best.P.Grade, best.P.Score, best.P.Rank, best.P.Of, Math.Round(best.Km, 2));
        }
        return by;
    }

    public async Task<IActionResult> OnGetCsvAsync(CancellationToken ct)
    {
        var rows = await Order(Query()).Take(CsvMax).ToListAsync(ct);
        static string C(object? v) { var s = v switch { DateTime d => d.ToString("yyyy-MM-dd"), double x => x.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture), _ => v?.ToString() ?? "" };
            return s.IndexOfAny([',', '"', '\n', '\r']) < 0 ? s : "\"" + s.Replace("\"", "\"\"") + "\""; }
        var sb = new StringBuilder("Number,Kind,Type,Status,Rights,Holders,Client numbers,Township or area,Geologist district,Land district,Mining division,Issued,Anniversary,Due,Hectares,Latitude,Longitude,UTM easting,UTM northing,UTM zone\r\n");
        foreach (var r in rows)
        {
            var u = Utm.From(r.Lat, r.Lon);
            sb.AppendJoin(',', new object?[] { r.TenureId, r.Kind, r.Type, r.Status, r.Rights, r.Holders, r.Clients?.Trim(), r.Township, r.GeoDistrict, r.LandDistrict, r.Division,
                r.Issued, r.Anniversary, r.Due, r.Ha, Math.Round(r.Lat, 5), Math.Round(r.Lon, 5), u.E, u.N, u.Zone }.Select(C)).Append("\r\n");
        }
        return File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray(), "text/csv", "ore-brain-claims.csv");
    }

    IQueryable<MlasClaim> Order(IQueryable<MlasClaim> q) => Sort switch
    {
        null or "" when Spot is { } p => q.OrderBy(c => (c.Lat - p.Lat) * (c.Lat - p.Lat) + (c.Lon - p.Lon) * Math.Cos(p.Lat * Math.PI / 180) * ((c.Lon - p.Lon) * Math.Cos(p.Lat * Math.PI / 180))).ThenBy(c => c.TenureId),
        "due" => q.OrderBy(c => c.Due == null).ThenBy(c => c.Due).ThenBy(c => c.TenureId),
        "holder" => q.OrderBy(c => c.Holders).ThenBy(c => c.TenureId),
        "town" => q.OrderBy(c => c.Township).ThenBy(c => c.TenureId),
        "issued" => q.OrderByDescending(c => c.Issued).ThenBy(c => c.TenureId),
        _ => q.OrderBy(c => c.TenureId),   // plain text order: the index gives it without a sort (the PC is short of memory for big sorts)
    };

    IQueryable<MlasClaim> Query()
    {
        var q = db.MlasClaims.AsNoTracking();
        // numbers: a list (spaces / commas) = any of them exactly; one number with letters or a * = starts with
        var nums = (Number ?? "").Split([' ', ',', ';', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries).Take(500).Select(n => n.Trim().ToUpperInvariant()).ToList();
        if (nums.Count == 1 && nums[0].EndsWith('*')) { var s = Esc(nums[0].TrimEnd('*')) + "%"; q = q.Where(c => EF.Functions.Like(c.TenureId, s)); }
        else if (nums.Count > 0) q = q.Where(c => nums.Contains(c.TenureId));
        foreach (var w in Words(Holder)) q = q.Where(c => EF.Functions.Like(c.Holders, w));
        var cls = (Client ?? "").Split([' ', ',', ';'], StringSplitOptions.RemoveEmptyEntries).Where(x => x.All(char.IsDigit)).Take(10).Select(x => "% " + x + " %").ToList();
        if (cls.Count > 0) q = q.Where(Any(cls));
        // township: the name starts with what was typed ("teck" = Teck, "factor" = Factor Lake Area), so the Township index is used (a "contains" scan took ~6 s)
        if (!string.IsNullOrWhiteSpace(Township)) { var t = Esc(Regex.Replace(Township.Trim(), @"\s+", " ")) + "%"; q = q.Where(c => EF.Functions.Like(c.Township, t)); }
        if (!string.IsNullOrWhiteSpace(GeoDistrict)) q = q.Where(c => c.GeoDistrict == GeoDistrict);
        if (!string.IsNullOrWhiteSpace(LandDistrict)) q = q.Where(c => c.LandDistrict == LandDistrict);
        if (!string.IsNullOrWhiteSpace(Division)) q = q.Where(c => c.Division == Division);
        if (!string.IsNullOrWhiteSpace(Kind) && Kinds.Contains(Kind)) q = q.Where(c => c.Kind == Kind);
        if (!string.IsNullOrWhiteSpace(Status)) q = q.Where(c => c.Status == Status);
        if (DueFrom is { } d0) q = q.Where(c => c.Due >= d0.Date);
        if (DueTo is { } d1) q = q.Where(c => c.Due <= d1.Date);
        if (IssuedFrom is int y0) { var t = new DateTime(Math.Clamp(y0, 1800, 2100), 1, 1); q = q.Where(c => c.Issued >= t); }
        if (IssuedTo is int y1) { var t = new DateTime(Math.Clamp(y1, 1800, 2100) + 1, 1, 1); q = q.Where(c => c.Issued < t); }
        if (Spot is { } sp)   // pieces whose inside point is in the square of KmUsed round the spot (IX_MlasClaims_Lat_Lon)
        {
            var (bs, bn, bw, be) = Utm.Box(sp.Lat, sp.Lon, KmUsed);
            q = q.Where(c => c.Lat >= bs && c.Lat <= bn && c.Lon >= bw && c.Lon <= be);
        }
        return q;
    }

    /// <summary>Clients LIKE any of the patterns, as one SQL OR.</summary>
    static System.Linq.Expressions.Expression<Func<MlasClaim, bool>> Any(List<string> patterns)
    {
        var x = System.Linq.Expressions.Expression.Parameter(typeof(MlasClaim), "x");
        var field = System.Linq.Expressions.Expression.Property(x, nameof(MlasClaim.Clients));
        var like = typeof(DbFunctionsExtensions).GetMethod(nameof(DbFunctionsExtensions.Like), [typeof(DbFunctions), typeof(string), typeof(string)])!;
        System.Linq.Expressions.Expression body = System.Linq.Expressions.Expression.Constant(false);
        foreach (var p in patterns)
            body = System.Linq.Expressions.Expression.OrElse(body, System.Linq.Expressions.Expression.Call(like, System.Linq.Expressions.Expression.Constant(EF.Functions), field, System.Linq.Expressions.Expression.Constant(p)));
        return System.Linq.Expressions.Expression.Lambda<Func<MlasClaim, bool>>(body, x);
    }

    static string Esc(string w) => w.Replace("[", "[[]").Replace("%", "[%]").Replace("_", "[_]");
    static IEnumerable<string> Words(string? s) => (s ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(8).Select(w => "%" + Esc(w) + "%");

    public string Link(int page, string? handler = null, string? sort = null)
    {
        var d = new Dictionary<string, string?> { ["Number"] = Number, ["Holder"] = Holder, ["Client"] = Client, ["Township"] = Township, ["GeoDistrict"] = GeoDistrict,
            ["LandDistrict"] = LandDistrict, ["Division"] = Division, ["Kind"] = Kind, ["Status"] = Status, ["DueFrom"] = DueFrom?.ToString("yyyy-MM-dd"),
            ["DueTo"] = DueTo?.ToString("yyyy-MM-dd"), ["IssuedFrom"] = IssuedFrom?.ToString(), ["IssuedTo"] = IssuedTo?.ToString(), ["Near"] = Near, ["Km"] = Km?.ToString(System.Globalization.CultureInfo.InvariantCulture), ["Sort"] = sort ?? Sort,
            ["p"] = page > 1 ? page.ToString() : null, ["handler"] = handler };
        return "/claims/search" + Microsoft.AspNetCore.Http.QueryString.Create(d.Where(kv => !string.IsNullOrWhiteSpace(kv.Value)));
    }
}
