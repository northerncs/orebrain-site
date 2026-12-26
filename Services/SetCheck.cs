using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite;
using NetTopologySuite.Geometries;
using NetTopologySuite.Geometries.Prepared;
using OreBrain.Data;

namespace OreBrain.Services;

/// <summary>
/// Set check (2026-12-25, Graham: "Build set check", "Don't be building this for Ore Group specifically but more generic"): for ANY
/// highlight set, what may be missing or stale, read from our own copy of the province's claim list (MlasClaims, synced nightly) - no live
/// calls. Four lists:
///  (1) each property's claims: gone from the register, now held by someone else, due within 60 days;
///  (2) same holder, not in the set: other ground of the holders who hold the set's own ground (a holder = ≥10% of a property's claims);
///  (3) partners: holders sharing the set's own claims, with their ground within 5 km of it;
///  (4) inside the outline, not ours: other holders' claims whose point lies inside the set's own outlines.
/// Nothing changes by itself: the Admin page adds a group as a new property / neighbour, adds it to a property, or ignores it.
/// People are never named: a private holder shows as "Private holder", without a client number.
/// </summary>
public static class SetCheck
{
    public sealed record Prop(int Id, string Name, bool Neighbour, int Claims, int Found, List<string> Gone, List<(string Id, string Holder)> Changed,
        int DueSoon, DateTime? NextDue, List<string> Holders);
    public sealed record Group(string Key, string Kind, string Holder, string? Client, bool Person, string Town, int Count, double Ha,
        List<string> Ids, string? Near, DateTime? NextDue, string? Why);
    public sealed record Result(List<Prop> Props, List<Group> Same, List<Group> Partners, List<Group> Inside, HashSet<string> Ignored, DateTime? Synced);

    sealed record Row(string TenureId, string Kind, string? Holders, string? Clients, double? Ha, double Lat, double Lon, string? Township, DateTime? Due);
    sealed record Who(string Client, string Name, bool Person, double Share);

    /// <summary>"Name (75%); Private holder (25%)" + " 413247 10010596 " → each holder with its client number (same order).</summary>
    static List<Who> Holders(string? holders, string? clients)
    {
        var raw = (holders ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        var names = raw.Select(x => System.Text.RegularExpressions.Regex.Replace(x, @"\s*\(\d+(\.\d+)?%\)\s*$", "").Trim()).ToList();
        var shares = raw.Select(x => System.Text.RegularExpressions.Regex.Match(x, @"\((\d+(\.\d+)?)%\)\s*$") is { Success: true } m
            ? double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) / 100 : (double?)null).ToList();
        var nums = (clients ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        var list = new List<Who>();
        for (var i = 0; i < nums.Count; i++)
        {
            var n = i < names.Count && names.Count == nums.Count ? names[i] : "Holder " + nums[i];
            var sh = i < shares.Count && names.Count == nums.Count && shares[i] is { } x ? x : 1.0 / nums.Count;   // no % printed = equal shares
            list.Add(new Who(nums[i], n, n.StartsWith("Private holder", StringComparison.OrdinalIgnoreCase), sh));
        }
        return list;
    }

    /// <summary>The main holders' names of a property's claims (as on the register: "Private holder" for people): 10%+ of the claims,
    /// each counted by the holder's share of it. Used here and by the ★ on /map/ranks (AllReports), so both agree.</summary>
    public static List<string> MainNames(List<(string? Holders, string? Clients)> claims)
    {
        var all = claims.Select(c => Holders(c.Holders, c.Clients).DistinctBy(w => w.Client).ToList()).ToList();
        return all.SelectMany(x => x).GroupBy(w => w.Client).Where(g => g.Sum(w => w.Share) * 10 >= Math.Max(1, claims.Count))
            .Select(g => g.First().Name).Distinct().ToList();
    }

    static string IgnorePath(IWebHostEnvironment env, int setId) => Path.Combine(env.ContentRootPath, "App_Data", "set-check", setId + ".json");
    public static HashSet<string> Ignored(IWebHostEnvironment env, int setId)
    {
        var p = IgnorePath(env, setId);
        try { return File.Exists(p) ? JsonSerializer.Deserialize<HashSet<string>>(File.ReadAllText(p)) ?? [] : []; } catch { return []; }
    }
    public static void SaveIgnored(IWebHostEnvironment env, int setId, HashSet<string> keys)
    {
        var p = IgnorePath(env, setId);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllText(p, JsonSerializer.Serialize(keys.Order()));
    }

    public static async Task<Result> RunAsync(AppDbContext db, IWebHostEnvironment env, int setId, CancellationToken ct = default)
    {
        var props = await db.HighlightProperties.AsNoTracking().Where(p => p.SetId == setId).Include(p => p.Claims)
            .OrderBy(p => p.IsNeighbour).ThenBy(p => p.SortOrder).ToListAsync(ct);
        var ids = props.ToDictionary(p => p.Id, p => p.Claims.Select(c => Mlas.IdOf(c.Kind, c.Number)).Distinct(StringComparer.OrdinalIgnoreCase).ToList());
        var all = ids.Values.SelectMany(x => x).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var allList = all.ToList();
        var reg = new Dictionary<string, Row>(StringComparer.OrdinalIgnoreCase);
        foreach (var chunk in allList.Chunk(2000))
            foreach (var r in await Q(db.MlasClaims.Where(m => chunk.Contains(m.TenureId))).ToListAsync(ct)) reg.TryAdd(r.TenureId, r);
        var soon = DateTime.UtcNow.Date.AddDays(60);
        var gf = NtsGeometryServices.Instance.CreateGeometryFactory(4326);

        // (1) each property, and who holds it (≥10% of its claims found on the register)
        var outProps = new List<Prop>();
        var mainOf = new Dictionary<int, List<Who>>();
        foreach (var p in props)
        {
            var found = ids[p.Id].Where(reg.ContainsKey).Select(i => reg[i]).ToList();
            // a main holder = 10%+ of the property, each claim counted by the holder's share of it (a 25% partner on a fifth of it is a partner)
            var counts = found.SelectMany(r => Holders(r.Holders, r.Clients).DistinctBy(w => w.Client)).GroupBy(w => w.Client)
                .Select(g => (W: g.First(), N: g.Sum(w => w.Share))).ToList();
            var main = counts.Where(c => c.N * 10 >= Math.Max(1, found.Count)).OrderByDescending(c => c.N).Select(c => c.W).ToList();
            mainOf[p.Id] = main;
            var mainIds = main.Select(w => w.Client).ToHashSet();
            var changed = found.Where(r => !Holders(r.Holders, r.Clients).Any(w => mainIds.Contains(w.Client)))
                .Select(r => (r.TenureId, Label(Holders(r.Holders, r.Clients)))).ToList();
            var dues = found.Where(r => r.Due is not null && r.Due >= DateTime.UtcNow.Date).Select(r => r.Due!.Value).ToList();
            outProps.Add(new Prop(p.Id, p.Name, p.IsNeighbour, ids[p.Id].Count, found.Count, ids[p.Id].Where(i => !reg.ContainsKey(i)).ToList(), changed,
                dues.Count(d => d <= soon), dues.Count > 0 ? dues.Min() : null, main.Select(w => w.Person ? "Private holder" : w.Name).Distinct().ToList()));
        }

        var own = props.Where(p => !p.IsNeighbour).ToList();
        var shapes = own.Where(p => p.Outline is not null).Select(p => (p.Name, G: p.Outline!, P: PreparedGeometryFactory.Prepare(p.Outline!))).ToList();
        string? NearestName(double lat, double lon, out double km)
        {
            km = double.MaxValue; string? best = null;
            var pt = gf.CreatePoint(new Coordinate(lon, lat));
            foreach (var s in shapes) { var d = Mlas.Km(pt, s.G); if (d < km) { km = d; best = s.Name; } }
            return best;
        }
        var ownMain = own.SelectMany(p => mainOf[p.Id]).DistinctBy(w => w.Client).ToList();
        var ownMainIds = ownMain.Select(w => w.Client).ToHashSet();

        // (2) same holder, not in the set: grouped by holder and township
        var same = new List<Group>();
        foreach (var w in ownMain)
        {
            var pat = "% " + w.Client + " %";
            var rows = await Q(db.MlasClaims.Where(m => EF.Functions.Like(m.Clients!, pat))).ToListAsync(ct);
            foreach (var g in rows.Where(r => !all.Contains(r.TenureId)).GroupBy(r => r.Township ?? "No township"))
            {
                var c = Centre(g);
                var near = NearestName(c.Lat, c.Lon, out var km);
                same.Add(Make("same|" + w.Client + "|" + g.Key, "same", w, g.Key, g.ToList(), near,
                    near is null ? null : km < 0.5 ? "touches " + near : $"{km:0.#} km from {near}"));
            }
        }

        // (3) partners: on the set's own claims with a main holder, but not main themselves; their ground within 5 km of the set's own
        var partners = new List<Group>();
        var joint = own.SelectMany(p => ids[p.Id]).Where(reg.ContainsKey).Select(i => reg[i])
            .SelectMany(r => Holders(r.Holders, r.Clients)).Where(w => !ownMainIds.Contains(w.Client)).GroupBy(w => w.Client)
            .Select(g => (W: g.First(), N: g.Count())).ToList();
        if (shapes.Count > 0)
        {
            var box = new Envelope(); foreach (var s in shapes) box.ExpandToInclude(s.G.EnvelopeInternal); box.ExpandBy(0.08);
            foreach (var (w, n) in joint)
            {
                var pat = "% " + w.Client + " %";
                var rows = (await Q(db.MlasClaims.Where(m => EF.Functions.Like(m.Clients!, pat) && m.Lat >= box.MinY && m.Lat <= box.MaxY && m.Lon >= box.MinX && m.Lon <= box.MaxX)).ToListAsync(ct))
                    .Where(r => !all.Contains(r.TenureId) && NearestName(r.Lat, r.Lon, out var km) is not null && km <= 5).ToList();
                var c = rows.Count > 0 ? Centre(rows) : (Lat: 0d, Lon: 0d);
                var near = rows.Count > 0 ? NearestName(c.Lat, c.Lon, out _) : null;
                partners.Add(Make("partner|" + w.Client, "partner", w, rows.Count > 0 ? string.Join(", ", rows.Select(r => r.Township).Distinct().Take(3)) : "", rows, near,
                    $"shares {n} of the set's own claims" + (rows.Count > 0 ? $"; {rows.Count} more of its own within 5 km" : "; nothing more of its own within 5 km")));
            }

            // (4) inside the set's own outlines, held by someone else (grouped by first holder and township)
            var inside = new List<Group>();
            var cand = await Q(db.MlasClaims.Where(m => m.Lat >= box.MinY && m.Lat <= box.MaxY && m.Lon >= box.MinX && m.Lon <= box.MaxX)).ToListAsync(ct);
            var hits = cand.Where(r => !all.Contains(r.TenureId))
                .Select(r => (R: r, W: Holders(r.Holders, r.Clients)))
                .Where(x => x.W.Count > 0 && !x.W.Any(w => ownMainIds.Contains(w.Client)))
                .Where(x => { var pt = gf.CreatePoint(new Coordinate(x.R.Lon, x.R.Lat)); return shapes.Any(s => s.P.Covers(pt)); }).ToList();
            foreach (var g in hits.GroupBy(x => (x.W[0].Client, Town: x.R.Township ?? "No township")))
            {
                var w = g.First().W[0];
                var c = Centre(g.Select(x => x.R));
                inside.Add(Make("inside|" + g.Key.Client + "|" + g.Key.Town, "inside", w, g.Key.Town, g.Select(x => x.R).ToList(),
                    NearestName(c.Lat, c.Lon, out _), "inside the outline of " + NearestName(c.Lat, c.Lon, out _)));
            }
            return new Result(outProps, Sort(same), Sort(partners), Sort(inside), Ignored(env, setId), await SyncedAsync(env));
        }
        return new Result(outProps, Sort(same), Sort(partners), [], Ignored(env, setId), await SyncedAsync(env));
    }

    static IQueryable<Row> Q(IQueryable<MlasClaim> q) =>
        q.Select(m => new Row(m.TenureId, m.Kind, m.Holders, m.Clients, m.Ha, m.Lat, m.Lon, m.Township, m.Due));
    static (double Lat, double Lon) Centre(IEnumerable<Row> rows) { var l = rows.ToList(); return (l.Average(r => r.Lat), l.Average(r => r.Lon)); }
    static string Label(List<Who> w) => w.Count == 0 ? "no holder given" : string.Join("; ", w.Select(x => x.Person ? "Private holder" : x.Name).Distinct());
    static List<Group> Sort(List<Group> g) => g.OrderByDescending(x => x.Ha).ToList();
    static Group Make(string key, string kind, Who w, string town, List<Row> rows, string? near, string? why)
    {
        var dues = rows.Where(r => r.Due is not null && r.Due >= DateTime.UtcNow.Date).Select(r => r.Due!.Value).ToList();
        return new Group(key, kind, w.Person ? "Private holder" : w.Name, w.Person ? null : w.Client, w.Person, town, rows.Count, Math.Round(rows.Sum(r => r.Ha ?? 0)),
            rows.Select(r => r.TenureId).Order(StringComparer.Ordinal).ToList(), near, dues.Count > 0 ? dues.Min() : null, why);
    }

    /// <summary>When our copy of the claim list was last synced (the nightly claim sync's log), or null.</summary>
    static async Task<DateTime?> SyncedAsync(IWebHostEnvironment env)
    {
        var p = Path.Combine(env.ContentRootPath, "App_Data", "claim-sync.json");
        try
        {
            if (!File.Exists(p)) return null;
            using var d = JsonDocument.Parse(await File.ReadAllTextAsync(p));
            var runs = d.RootElement.TryGetProperty("runs", out var r) ? r : d.RootElement;
            var last = runs.ValueKind == JsonValueKind.Array ? runs.EnumerateArray().LastOrDefault() : runs;
            return last.ValueKind == JsonValueKind.Object && last.TryGetProperty("utc", out var u) && u.TryGetDateTime(out var t) ? t : null;
        }
        catch { return null; }
    }

    /// <summary>A register id ("LEA-109682", "123456") as a set claim (kind + number), the way Admin stores them.</summary>
    public static HighlightClaim ClaimOf(string id)
    {
        var parts = id.Split('-');
        if (parts.Length == 2)
            return new HighlightClaim { Kind = parts[0].ToUpperInvariant() switch { "LEA" => "lease", "PAT" => "patent", "MLO" => "licence", _ => "claim" }, Number = parts[1] };
        return new HighlightClaim { Kind = "claim", Number = id };
    }

    internal static string Today => DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
