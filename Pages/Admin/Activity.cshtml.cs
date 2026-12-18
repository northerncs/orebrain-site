using OreBrain.Data;
using OreBrain.Services;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace OreBrain.Pages.Admin;

/// <summary>Admin → Activity: who signed in and which protected files they opened (moved here from the old one-page Admin).
/// Owner 2026-11-04 ("can this be a link? … time on page? any other helpful info?"): each row links to what was opened, shows
/// roughly how long the person stayed on it (the gap to their next row, up to <see cref="IdleMinutes"/>), its kind and the
/// device/IP; a per-person summary sits on top; ?who= and ?kind= filter. No new table: everything comes from AccessLogs.</summary>
public class ActivityModel(AppDbContext db) : PageModel
{
    /// <summary>A gap longer than this ends a visit: the row gets no time and the next row starts a new visit.</summary>
    public const int IdleMinutes = 30;

    public record Row(AccessLog Log, string Kind, string Label, string? Href, TimeSpan? Stay, bool NewVisit, string? Device);
    public record Person(string Who, int Visits, TimeSpan Time, int Opened, int SignIns, int Failed, DateTime LastUtc, string? Top);

    public List<Row> Recent { get; private set; } = [];
    public List<Person> People { get; private set; } = [];
    public List<string> Everyone { get; private set; } = [];
    public string? Who { get; private set; }
    /// <summary>Level groups in the Who picker (owner 2026-12-02: "everyone, public, investors, admin, super admin"): ?who=@public /
    /// @investor / @admin / @super shows every login at that level (the same rule as People › Logins). Names that are no login
    /// (failed sign-ins with a typed name) count as Public. Null when ?who= is one person or Everyone.</summary>
    public UsersModel.Level? Group { get; private set; }
    public static readonly (string Key, UsersModel.Level Level, string Name)[] Groups =
        [("@public", UsersModel.Level.Public, "Public"), ("@investor", UsersModel.Level.Investor, "Investors"),
         ("@admin", UsersModel.Level.Admin, "Admin"), ("@super", UsersModel.Level.Super, "Super admin")];
    /// <summary>How many people in the picker are at each level.</summary>
    public Dictionary<UsersModel.Level, int> GroupCounts { get; private set; } = [];
    public string WhoLabel => Group is { } g ? Groups.First(x => x.Level == g).Name : Who ?? "Everyone";
    public string? Kind { get; private set; }
    /// <summary>Our own connections (OwnerIps): an IP from one reads "Graham · testing" (owner 2026-11-21).</summary>
    public IReadOnlyDictionary<string, string> Ours { get; private set; } = new Dictionary<string, string>();
    public string? OursOf(string? ip) => OwnerIps.Who(Ours, ip);

    // ---- Reset history (owner 2026-11-21: "I reset user and I still see history … We need a reset history on the activity page"):
    // People › Edit › Reset history writes UserHistoryReset (Users.cshtml.cs); here a reset login's older rows are hidden, not deleted
    // (?all=1 shows them again), and a ?who= Investor/Public login gets the same Reset history button.
    public record ResetOf(string Email, DateTime ResetUtc);
    public bool ShowAll { get; private set; }
    public DateTime? WhoResetUtc { get; private set; }
    public int HiddenOlder { get; private set; }
    /// <summary>The ?who= login's id when it is an Investor/Public login (no Admin role) – the Reset history button is shown.</summary>
    public string? WhoResettableId { get; private set; }

    public async Task OnGetAsync(string? who, string? kind, int? all)
    {
        ShowAll = all == 1;
        Who = string.IsNullOrWhiteSpace(who) ? null : who.Trim();
        Kind = kind is "file" or "map" or "sign-in" or "failed" or "admin" ? kind : null;
        var since = DateTime.UtcNow.AddDays(-30);
        Ours = await OwnerIps.MapAsync(db, HttpContext.RequestServices.GetRequiredService<IConfiguration>());
        Everyone = await db.AccessLogs.AsNoTracking().Where(a => a.UtcTime >= since && a.UserName != null)
            .Select(a => a.UserName!).Distinct().OrderBy(n => n).ToListAsync();

        // each name's level: a login found by email or user name; a permanent lock = Public (as UsersModel.LevelOfAsync)
        var logins = await db.Users.AsNoTracking().Select(u => new { u.Id, u.Email, u.UserName, u.LockoutEnd }).ToListAsync();
        var roleRows = await (from ur in db.UserRoles join r in db.Roles on ur.RoleId equals r.Id select new { ur.UserId, r.Name }).ToListAsync();
        var rolesOf = roleRows.GroupBy(x => x.UserId).ToDictionary(g => g.Key, g => g.Select(x => x.Name).ToHashSet());
        var levelOf = new Dictionary<string, UsersModel.Level>(StringComparer.OrdinalIgnoreCase);
        foreach (var u in logins)
        {
            var rs = rolesOf.TryGetValue(u.Id, out var x) ? x : [];
            var lv = u.LockoutEnd is { } e && e > DateTimeOffset.MaxValue.AddYears(-1) ? UsersModel.Level.Public
                   : rs.Contains(Seeder.SuperRole) ? UsersModel.Level.Super : rs.Contains(Seeder.AdminRole) ? UsersModel.Level.Admin
                   : rs.Contains(Seeder.DataRoomRole) ? UsersModel.Level.Investor : UsersModel.Level.Public;
            if (u.Email is not null) levelOf[u.Email] = lv;
            if (u.UserName is not null) levelOf.TryAdd(u.UserName, lv);
        }
        UsersModel.Level LevelOf(string n) => levelOf.TryGetValue(n, out var l) ? l : UsersModel.Level.Public;
        GroupCounts = Everyone.GroupBy(LevelOf).ToDictionary(g => g.Key, g => g.Count());
        var grp = Groups.FirstOrDefault(x => string.Equals(x.Key, Who, StringComparison.OrdinalIgnoreCase));
        List<string>? names = null;
        if (grp.Key is not null) { Group = grp.Level; Who = grp.Key; names = Everyone.Where(n => LevelOf(n) == grp.Level).ToList(); }
        var one = Who is not null && Group is null;

        var q = db.AccessLogs.AsNoTracking();
        if (one) q = q.Where(a => a.UserName == Who);
        else if (names is not null) q = q.Where(a => a.UserName != null && names.Contains(a.UserName));
        var logs = await q.OrderByDescending(a => a.UtcTime).Take(one ? 1000 : 600).ToListAsync();

        var resets = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var r in await db.Database.SqlQuery<ResetOf>(
                $"SELECT u.Email AS Email, h.ResetUtc AS ResetUtc FROM UserHistoryReset h JOIN AspNetUsers u ON u.Id = h.UserId WHERE u.Email IS NOT NULL").ToListAsync())
                resets[r.Email] = r.ResetUtc;
        }
        catch { }   // (no reset made yet: the table doesn't exist)
        if (one && resets.TryGetValue(Who!, out var wr)) WhoResetUtc = wr;
        if (!ShowAll && resets.Count > 0)
        {
            var before = logs.Count;
            logs = logs.Where(a => a.UserName is null || !resets.TryGetValue(a.UserName, out var t) || a.UtcTime >= t).ToList();
            HiddenOlder = before - logs.Count;
        }
        if (!one) logs = logs.Take(300).ToList();
        if (one)
        {
            var u = await db.Users.AsNoTracking().Where(x => x.Email == Who).Select(x => x.Id).FirstOrDefaultAsync();
            if (u is not null && !await (from ur in db.UserRoles join r in db.Roles on ur.RoleId equals r.Id
                                          where ur.UserId == u && (r.Name == "Admin" || r.Name == "Super") select ur).AnyAsync())
                WhoResettableId = u;
        }

        // time on each row = until the same person's next row (newer rows come first, so "next" was seen already)
        var newer = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        var rows = new List<Row>(logs.Count);
        foreach (var a in logs)
        {
            var (k, label, href, device) = Describe(a.Path);
            var key = a.UserName ?? "";
            TimeSpan? stay = null;
            var gapToNext = newer.TryGetValue(key, out var next) ? next - a.UtcTime : (TimeSpan?)null;
            if (gapToNext is { } g && g.TotalMinutes <= IdleMinutes && k != "failed") stay = g;
            newer[key] = a.UtcTime;
            rows.Add(new Row(a, k, label, href, stay, false, device));
        }
        // a row starts a visit when the same person's previous (older) row is more than IdleMinutes before it, or there is none
        var older = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        for (var i = rows.Count - 1; i >= 0; i--)
        {
            var r = rows[i]; var key = r.Log.UserName ?? "";
            var starts = !older.TryGetValue(key, out var prev) || (r.Log.UtcTime - prev).TotalMinutes > IdleMinutes;
            older[key] = r.Log.UtcTime;
            rows[i] = r with { NewVisit = starts };
        }

        People = rows.Where(r => r.Log.UserName is not null && r.Log.UtcTime >= DateTime.UtcNow.AddDays(-7))
            .GroupBy(r => r.Log.UserName!, StringComparer.OrdinalIgnoreCase)
            .Select(g => new Person(g.Key, g.Count(r => r.NewVisit),
                TimeSpan.FromSeconds(g.Sum(r => r.Stay?.TotalSeconds ?? 0)),
                g.Count(r => r.Kind is "file" or "map"), g.Count(r => r.Kind == "sign-in"), g.Count(r => r.Kind == "failed"),
                g.Max(r => r.Log.UtcTime),
                g.Where(r => r.Kind == "file").GroupBy(r => r.Label).OrderByDescending(x => x.Count()).Select(x => x.Key).FirstOrDefault()))
            .OrderByDescending(p => p.LastUtc).ToList();

        Recent = (Kind is null ? rows : rows.Where(r => r.Kind == Kind)).Take(300).ToList();
    }

    /// <summary>What a logged Path is: kind, a readable label, a link to open it (null = nothing to open), and the device for sign-ins.</summary>
    public static (string Kind, string Label, string? Href, string? Device) Describe(string path)
    {
        if (path.StartsWith("(failed sign-in")) return ("failed", Inner(path), null, After(path));
        if (path.StartsWith("(sign-in")) return ("sign-in", Inner(path), null, After(path));
        if (path.StartsWith("(") || path.StartsWith("Admin ›")) return ("admin", path, AdminLink(path), null);
        if (path == "Area map") return ("map", "Ore Brain map – 2D", "/map?v=2d", null);
        if (path == "3D viewer") return ("map", "Ore Brain map – 3D", "/map?v=3d", null);
        if (path.StartsWith("readings/")) return ("file", path, $"/api/layers/{Uri.EscapeDataString(path[9..])}/readings.csv", null);
        var preview = path.EndsWith(" (preview)");
        var rel = preview ? path[..^10] : path;
        var url = "/files/" + string.Join('/', rel.Split('/').Select(Uri.EscapeDataString));
        var name = rel[(rel.LastIndexOf('/') + 1)..];
        var folder = rel.Contains('/') ? rel[..rel.LastIndexOf('/')] : "";
        var label = name == "index.json" && folder.Length > 0 ? folder[(folder.LastIndexOf('/') + 1)..] + " (map data)" : name;
        if (rel.Contains("/thumbs/")) label += " (small picture)";
        if (preview) label += " (preview)";
        return ("file", label, url, null);

        static string Inner(string p) { var e = p.IndexOf(')'); return e > 1 ? p[1..e] : p; }
        static string? After(string p) { var e = p.IndexOf(')'); return e > 0 && e + 1 < p.Length ? p[(e + 1)..].Trim() : null; }
        static string? AdminLink(string p) => p.Contains("Map access") ? "/Admin/MapAccess"
            : p.Contains("password") || p.Contains("login", StringComparison.OrdinalIgnoreCase) ? "/Admin/People" : null;
    }

    public static string Span(TimeSpan? t) => t is not { } s ? "" : s.TotalSeconds < 60 ? $"{(int)s.TotalSeconds} s"
        : s.TotalMinutes < 60 ? $"{(int)s.TotalMinutes} min" : $"{(int)s.TotalHours} h {s.Minutes} min";
}
