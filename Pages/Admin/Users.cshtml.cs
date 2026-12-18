using OreBrain.Data;
using OreBrain.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace OreBrain.Pages.Admin;

/// <summary>Admin › Users (owner 2026-10-24: "a users page where I can set them as public, investor, admin, or super admin"): every
/// login and its level, set by the Super user. Public = no roles and locked; Investor = DataRoom; Admin (Owner) = Admin + DataRoom;
/// Super admin = Super + Admin + DataRoom. Super-only (Program.cs AuthorizePage list). The last Super user can't be demoted, so the
/// site keeps a way in; every change goes to the Activity log as "(level) email: old → new".
/// "Send sign-in email" (owner 2026-10-24, one button – no separate "send password", since no readable password is ever stored): a
/// welcome with a "Choose your password" link while the login has no password, otherwise how to sign in plus a "set a new password"
/// link. The link is an Identity reset token (works once, for 30 days since 2026-11-20 – Services/LongLinkTokens.cs) on this site's own address and database, so it is made and sent
/// from the site the person signs in to; "Copy link" shows the same link when mail isn't set up. Both are logged on Activity; nothing
/// is sent by itself.
/// Since 2026-11-02 (owner: "so many duplications") this is Admin › People › Logins at /Admin/People, open to every Admin: People's
/// investor-login list, Passwords and Users are one list. An Admin (Owner) manages Public and Investor logins – level between those
/// two, edit, send, copy link, set password; anything touching an Admin or Super admin login (and Delete) stays with the Super user,
/// except that an Admin may set another Admin's password, as on the old Passwords page.</summary>
public class UsersModel(AppDbContext db, UserManager<IdentityUser> users, EnquiryMail mail) : PageModel
{
    public enum Level { Public, Investor, Admin, Super }

    public static string Label(Level l) => l switch { Level.Investor => "Investor", Level.Admin => "Admin (Owner)", Level.Super => "Super admin", _ => "Public" };

    public record Row(string UserId, string Email, string UserName, Level Level, bool Locked, bool Ended, DateTime? LastSignInUtc,
                      bool Demo, bool Mailed, bool HasPassword, string? Company, DateTime? EmailedUtc,
                      DateTime? ExpiresUtc = null, DateTime? NdaSignedUtc = null, int Files = 0);

    public bool IsSuper => User.IsInRole(Seeder.SuperRole);
    /// <summary>What the signed-in Admin may do to a login at this level: the Super user anything, an Admin only Public and Investor.</summary>
    public bool CanManage(Level l) => IsSuper || l is Level.Public or Level.Investor;
    const string NotYours = "Only the Super admin can change Admin and Super admin logins.";

    public List<Row> Rows { get; private set; } = [];
    public int SuperCount { get; private set; }

    // People screen redesign (owner 2026-11-03, Banners\people-screen-spec.md): status pills, level toggles, search, bulk actions, Invite tab.
    // The filter lives in the query string (status, lv, q) and rides along on every post as route data, so a click returns to the same view.
    [BindProperty(SupportsGet = true)] public string? Status { get; set; }
    [BindProperty(SupportsGet = true)] public string? Q { get; set; }
    /// <summary>Level toggles that are on, as letters S / A / I; null = all three, "-" = none.</summary>
    [BindProperty(SupportsGet = true)] public string? Lv { get; set; }
    /// <summary>"invite" = the Invite tab.</summary>
    [BindProperty(SupportsGet = true)] public string? Tab { get; set; }

    public bool InviteTab => Tab == "invite";
    // All is the default view (owner 2026-12-08); ?status=active shows Active only
    public string StatusKey => Status is "active" or "attention" or "locked" ? Status : "all";
    public string LvOn => Lv is null ? "SAI" : new string(Lv.Where(c => c is 'S' or 'A' or 'I').Distinct().ToArray());
    public static char LvChar(Level l) => l switch { Level.Super => 'S', Level.Admin => 'A', _ => 'I' };

    /// <summary>Lists can only be Investor or Public – checked on the server for the Invite tab and for bulk Set level.</summary>
    static readonly string[] BulkAllowedLevels = ["Investor", "Public"];

    public Dictionary<string, int> StatusCounts { get; private set; } = new() { ["active"] = 0, ["attention"] = 0, ["locked"] = 0, ["all"] = 0 };
    public Dictionary<char, int> LevelCounts { get; private set; } = new() { ['S'] = 0, ['A'] = 0, ['I'] = 0 };
    public List<Row> Shown { get; private set; } = [];

    /// <summary>Locked = Public or access ended; Needs attention = never signed in, no password, or access ends within 30 days; else Active.</summary>
    public static string StatusOf(Row r) =>
        r.Level == Level.Public || r.Ended ? "locked"
        : r.LastSignInUtc is null || !r.HasPassword || (r.ExpiresUtc is { } x && x < DateTime.UtcNow.AddDays(30)) ? "attention" : "active";

    public static List<string> Reasons(Row r)
    {
        var w = new List<string>();
        if (r.LastSignInUtc is null) w.Add("Never signed in");
        if (!r.HasPassword) w.Add("No password yet");
        if (r.ExpiresUtc is { } x && x >= DateTime.UtcNow && x < DateTime.UtcNow.AddDays(30)) w.Add($"Access ends in {Math.Max(1, (int)Math.Ceiling((x - DateTime.UtcNow).TotalDays))} days");
        return w;
    }

    /// <summary>Route data that keeps the current filter on a post / redirect.</summary>
    public Dictionary<string, string?> KeepRoute(string? status = null)
    {
        var d = new Dictionary<string, string?>();
        status ??= StatusKey;
        if (status != "all") d["status"] = status;
        if (!string.IsNullOrWhiteSpace(Q)) d["q"] = Q.Trim();
        if (Lv is not null) d["lv"] = Lv;
        return d;
    }

    /// <summary>A link to this page with another status and/or level set (null keeps the current one).</summary>
    public string Url(string? status = null, string? lv = "\0")
    {
        var d = KeepRoute(status);
        if (lv != "\0") { if (lv is null) d.Remove("lv"); else d["lv"] = lv; }
        return "/Admin/People" + (d.Count == 0 ? "" : "?" + string.Join("&", d.Select(kv => $"{kv.Key}={Uri.EscapeDataString(kv.Value ?? "")}")));
    }

    /// <summary>The Lv value after switching one level toggle (null when all three are on).</summary>
    public string? ToggledLv(char c)
    {
        var on = LvOn.ToList();
        if (!on.Remove(c)) on.Add(c);
        var s = new string("SAI".Where(on.Contains).ToArray());
        return s == "SAI" ? null : s.Length == 0 ? "-" : s;
    }
    [TempData] public string? Flash { get; set; }
    [TempData] public string? PwFlash { get; set; }
    /// <summary>The one-time link from "Copy link", shown once.</summary>
    [TempData] public string? LinkShown { get; set; }
    [TempData] public string? LinkFor { get; set; }

    // not "(sign-in…": that prefix is how the page finds each person's own last sign-in
    const string SentTag = "(email sent) ";
    /// <summary>A link made on this PC points at this PC and its database, so it is no use to anyone else.</summary>
    public bool OnThisPc => Request.Host.Host is "localhost" or "127.0.0.1" or "[::1]";
    string Site => Seo.LinkBase(HttpContext);

    async Task<Level> LevelOfAsync(IdentityUser u)
    {
        // only a permanent lock (Public, ended test logins, the retired mailbox) means Public; a 15-minute wrong-password lockout keeps the level
        if (u.LockoutEnd is { } e && e > DateTimeOffset.MaxValue.AddYears(-1)) return Level.Public;
        var roles = await users.GetRolesAsync(u);
        return roles.Contains(Seeder.SuperRole) ? Level.Super : roles.Contains(Seeder.AdminRole) ? Level.Admin
             : roles.Contains(Seeder.DataRoomRole) ? Level.Investor : Level.Public;
    }

    public async Task OnGetAsync()
    {
        await LoadEditAsync();
        var all = await users.Users.OrderBy(u => u.Email).ToListAsync();
        var access = await db.Partners.ToDictionaryAsync(p => p.UserId);
        // last used (owner 2026-11-02: "the last action done"): the LastUsed row, or older signs of use – their own AccessLogs rows
        // (sign-ins, files, admin changes; not failed sign-ins) and partner visits
        var used = await LastUsed.AllAsync(db);
        var logged = await db.AccessLogs.Where(a => a.UserName != null && !a.Path.StartsWith("(failed"))
            .GroupBy(a => a.UserName!).Select(g => new { g.Key, Last = g.Max(a => a.UtcTime) })
            .ToDictionaryAsync(x => x.Key, x => x.Last, StringComparer.OrdinalIgnoreCase);
        var files = await db.AccessLogs.Where(a => a.UserName != null && !a.Path.StartsWith("(") && !a.Path.StartsWith("Admin ›")
                                                   && a.Path != "3D viewer" && a.Path != "Area map" && !a.Path.StartsWith("readings/"))
            .GroupBy(a => a.UserName!).Select(g => new { g.Key, N = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.N, StringComparer.OrdinalIgnoreCase);
        var visited = new Dictionary<string, DateTime>();
        try   // PartnerTracking's table (plain SQL, may not exist yet on a fresh database)
        {
            foreach (var v in await db.Database.SqlQueryRaw<LastUsed.Row>(
                         "SELECT UserId, MAX(LastUtc) AS LastUtc FROM PartnerVisits WHERE UserId NOT LIKE 'v:%' GROUP BY UserId").ToListAsync())
                visited[v.UserId] = v.LastUtc;
        }
        catch { }
        var emailed = (await db.AccessLogs.Where(a => a.Path.StartsWith(SentTag)).Select(a => new { a.Path, a.UtcTime }).ToListAsync())
            .GroupBy(a => a.Path[SentTag.Length..].Split(':')[0]).ToDictionary(g => g.Key, g => g.Max(a => a.UtcTime), StringComparer.OrdinalIgnoreCase);
        var mailed = new HashSet<string>();
        var demo = new HashSet<string>();
        // TODO: Mailing (demo/emailed flags) was left out of Ore Brain – see Knowledge Base\2026-12-18-site-setup.md.
        var resets = await ResetsAsync(db);   // (Reset history: signs of use from before it don't count)
        foreach (var u in all)
        {
            access.TryGetValue(u.Id, out var p);
            DateTime? last = null;
            var from = resets.TryGetValue(u.Id, out var rt) ? rt : DateTime.MinValue;
            void Later(DateTime t) { if (t > from && (last is null || t > last)) last = t; }
            if (used.TryGetValue(u.Id, out var t1)) Later(t1);
            if (logged.TryGetValue(u.UserName ?? "", out var t2)) Later(t2);
            if (logged.TryGetValue(u.Email ?? "", out var t3)) Later(t3);
            if (visited.TryGetValue(u.Id, out var t4)) Later(t4);
            var lvl = await LevelOfAsync(u);
            if (lvl == Level.Super) SuperCount++;
            Rows.Add(new Row(u.Id, u.Email ?? "", u.UserName ?? "", lvl, u.LockoutEnd > DateTimeOffset.UtcNow,
                p?.ExpiresUtc is { } x && x < DateTime.UtcNow, last,
                demo.Contains(u.Id) || (p?.Notes?.StartsWith("DEMO", StringComparison.Ordinal) ?? false), mailed.Contains(u.Id),
                await users.HasPasswordAsync(u), p?.Company, emailed.TryGetValue(u.Email ?? "", out var sent) ? sent : null,
                p?.ExpiresUtc, p?.NdaSignedUtc, files.TryGetValue(u.UserName ?? "", out var nf) ? nf : 0));
        }

        // status counts cover everyone (search aside); the level toggles then count within the chosen status, and Public logins are never
        // cut by a level toggle (they are the Locked ones)
        var q = (Q ?? "").Trim();
        var searched = q.Length == 0 ? Rows : Rows.Where(r => r.Email.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (var r in searched) { StatusCounts[StatusOf(r)]++; StatusCounts["all"]++; }
        var inStatus = searched.Where(r => StatusKey == "all" || StatusOf(r) == StatusKey).ToList();
        foreach (var r in inStatus.Where(r => r.Level != Level.Public)) LevelCounts[LvChar(r.Level)]++;
        var on = LvOn;
        Shown = inStatus.Where(r => r.Level == Level.Public || on.Contains(LvChar(r.Level))).ToList();
    }

    public record MailRow(string UserId, bool Demo);

    /// <summary>The level pill on a row: saves as soon as it is picked and answers with JSON for the Undo toast.</summary>
    public async Task<IActionResult> OnPostSetLevelAsync(string userId, Level level)
    {
        var u = await users.FindByIdAsync(userId);
        if (u is null) return new JsonResult(new { ok = false, message = "That login no longer exists." });
        var old = await LevelOfAsync(u);
        if (!CanManage(old) || !CanManage(level)) return new JsonResult(new { ok = false, message = NotYours, level = old.ToString() });
        var msg = await SetLevelAsync(u, level);
        var now = await LevelOfAsync(u);
        return new JsonResult(new { ok = now == level, message = msg ?? "No change.", level = now.ToString(), old = old.ToString() });
    }

    /// <summary>The gold bulk bar: resend / links / setLevel / lock for ticked rows. Bulk is capped at Investor (and Public): Admin and Super admin
    /// logins are skipped and a level other than Investor or Public is refused, whatever the form posts.</summary>
    public async Task<IActionResult> OnPostBulkAsync(string[] ids, string? action, string? level)
    {
        ids = (ids ?? []).Where(i => !string.IsNullOrWhiteSpace(i)).Distinct().Take(200).ToArray();
        if (ids.Length == 0) return BadRequest("Nothing is ticked.");
        if (action is not ("resend" or "links" or "setLevel" or "lock")) return BadRequest("Unknown action.");
        if (action == "setLevel" && (level is null || !BulkAllowedLevels.Contains(level)))
            return BadRequest("Lists can only be Investor or Public.");
        var target = action == "lock" ? Level.Public : action == "setLevel" ? Enum.Parse<Level>(level!) : Level.Investor;

        var done = 0; var notes = new List<string>(); var skipped = new List<string>();
        var links = new List<object>();
        foreach (var id in ids)
        {
            var u = await users.FindByIdAsync(id);
            if (u?.Email is null) continue;
            var lv = await LevelOfAsync(u);
            if (lv is Level.Admin or Level.Super || !CanManage(lv)) { skipped.Add(u.Email); continue; }
            switch (action)
            {
                case "resend":
                    var said = await SendAsync(u, lv);
                    if (said.StartsWith("Sent")) done++; else notes.Add(said);
                    break;
                case "links":
                    if (lv == Level.Public) { notes.Add($"{u.Email} is Public (locked)."); break; }
                    links.Add(new { email = u.Email, link = await LinkAsync(u) });
                    Log($"(link copied) {u.Email}");
                    done++;
                    break;
                default:
                    if (await SetLevelAsync(u, target) is { } m && !m.Contains("last Super")) done++;
                    break;
            }
        }
        await db.SaveChangesAsync();
        var verb = action switch { "resend" => "Sent a sign-in email to", "links" => "Made links for", _ => $"Set to {Label(target)}:" };
        var msg = $"{verb} {done} login{(done == 1 ? "" : "s")}."
                + (skipped.Count > 0 ? $" Skipped {skipped.Count} Admin/Super admin login{(skipped.Count == 1 ? "" : "s")} – change those one at a time." : "")
                + (notes.Count > 0 ? " " + string.Join(" ", notes.Take(3)) : "");
        if (action != "links") Flash = msg;
        return new JsonResult(new { ok = true, message = msg, links });
    }

    /// <summary>Sets the level (roles + lock), logs it, and says what happened; null when nothing changed.</summary>
    async Task<string?> SetLevelAsync(IdentityUser u, Level level)
    {
        var old = await LevelOfAsync(u);
        if (old == level) return null;
        if (old == Level.Super)
        {
            var supers = 0;
            foreach (var s in await users.GetUsersInRoleAsync(Seeder.SuperRole)) if (!(s.LockoutEnd > DateTimeOffset.UtcNow)) supers++;
            if (supers <= 1) return $"{u.Email} is the last Super admin – make someone else Super admin first, so the site keeps a way in.";
        }

        string[] want = level switch
        {
            Level.Super => [Seeder.SuperRole, Seeder.AdminRole, Seeder.DataRoomRole],
            Level.Admin => [Seeder.AdminRole, Seeder.DataRoomRole],
            Level.Investor => [Seeder.DataRoomRole],
            _ => [],
        };
        var have = await users.GetRolesAsync(u);
        var drop = have.Where(r => r is Seeder.SuperRole or Seeder.AdminRole or Seeder.DataRoomRole && !want.Contains(r)).ToArray();
        if (drop.Length > 0) await users.RemoveFromRolesAsync(u, drop);
        var add = want.Where(r => !have.Contains(r)).ToArray();
        if (add.Length > 0) await users.AddToRolesAsync(u, add);
        if (level == Level.Public)
        {
            await users.SetLockoutEnabledAsync(u, true);
            await users.SetLockoutEndDateAsync(u, DateTimeOffset.MaxValue);
        }
        else if (u.LockoutEnd > DateTimeOffset.UtcNow) await users.SetLockoutEndDateAsync(u, null);
        await users.UpdateSecurityStampAsync(u);   // the new level applies within 5 minutes (SecurityStampValidator)

        Log($"(level) {u.Email}: {Label(old)} → {Label(level)}");
        await db.SaveChangesAsync();
        return $"{u.Email}: {Label(old)} → {Label(level)}." + (level == Level.Public ? " Locked – they can't sign in." : "");
    }

    /// <summary>Edit user (owner 2026-10-24: "and need a edit user page"): /Admin/Users?edit={id} shows one login's details.</summary>
    [BindProperty(SupportsGet = true)] public string? Edit { get; set; }
    public record EditView(IdentityUser User, Level Level, PartnerAccess? Access, bool HasPassword, bool TwoStep, bool LastSuper);
    public EditView? Editing { get; private set; }

    public async Task LoadEditAsync()
    {
        if (string.IsNullOrEmpty(Edit) || await users.FindByIdAsync(Edit) is not { } u) return;
        var level = await LevelOfAsync(u);
        var supers = 0;
        if (level == Level.Super)
            foreach (var s in await users.GetUsersInRoleAsync(Seeder.SuperRole)) if (!(s.LockoutEnd > DateTimeOffset.UtcNow)) supers++;
        Editing = new EditView(u, level, await db.Partners.FindAsync(u.Id), await users.HasPasswordAsync(u),
                               await users.GetTwoFactorEnabledAsync(u), level == Level.Super && supers <= 1);
        WelcomeRow = await Welcome.GetAsync(db, u.Id);
        ResetUtc = (await ResetsAsync(db)).TryGetValue(u.Id, out var rs) ? rs : null;
    }

    /// <summary>The /map first-visit welcome for the login being edited (owner 2026-11-20; Services/Welcome.cs).</summary>
    public Welcome.Row? WelcomeRow { get; private set; }

    /// <summary>"Preview on /map" (demo review 2026-11-22): the welcome as that login will see it – the view drop-down's cookie set to
    /// their level first (an Investor's preview opens in the Partner view, like Requests' "Open their view"), so the demo's pages match.</summary>
    public async Task<IActionResult> OnGetWelcomePreviewAsync(string userId)
    {
        if (await users.FindByIdAsync(userId) is not { } u) return NotFound();
        var lvl = await LevelOfAsync(u);
        if (lvl is Level.Admin or Level.Super) Response.Cookies.Delete("kg_view", new() { Path = "/" });
        else Response.Cookies.Append("kg_view", lvl == Level.Public ? "public" : "partner", new() { Path = "/", SameSite = SameSiteMode.Lax });
        return LocalRedirect("/map?full=1&welcome=" + Uri.EscapeDataString(u.Id));
    }

    /// <summary>Start layers (owner 2026-12-09): /map in the Investor view with this investor picked in the "as" list, where ★ Save as their
    /// start sets them (Services/Welcome.cs).</summary>
    public async Task<IActionResult> OnGetStartOnMapAsync(string userId)
    {
        if (await users.FindByIdAsync(userId) is not { Email: { } email }) return NotFound();
        Response.Cookies.Append("kg_view", "partner", new() { Path = "/", SameSite = SameSiteMode.Lax });
        return LocalRedirect("/map?full=1&as=" + Uri.EscapeDataString(email));
    }

    public async Task<IActionResult> OnPostStartClearAsync(string userId)
    {
        var u = await users.FindByIdAsync(userId);
        if (u?.Email is null) { Flash = "That login no longer exists."; return RedirectToPage(); }
        if (!CanManage(await LevelOfAsync(u))) { Flash = "Not saved: " + NotYours; return RedirectToPage(null, new { edit = userId }); }
        await Welcome.SaveStartAsync(db, u.Id, null, User.Identity?.Name);
        Log($"(start layers) {u.Email}: cleared");
        await db.SaveChangesAsync();
        Flash = $"Start layers for {u.Email} cleared – they get everyone's start.";
        return RedirectToPage(null, null, new { edit = userId }, "startlayers");
    }

    /// <summary>"Demo viewed" toggle (owner 2026-11-22): on by itself when they finish or skip the /map demo; an Admin can set or clear it.</summary>
    public async Task<IActionResult> OnPostDemoAsync(string userId, bool on)
    {
        var u = await users.FindByIdAsync(userId);
        if (u?.Email is null) { Flash = "That login no longer exists."; return RedirectToPage(); }
        if (!CanManage(await LevelOfAsync(u))) { Flash = "Not saved: " + NotYours; return RedirectToPage(null, new { edit = userId }); }
        await Welcome.SetDemoAsync(db, u.Id, on ? $"set by {User.Identity?.Name}" : null);
        Log($"(demo viewed) {u.Email}: {(on ? "on" : "off")}");
        await db.SaveChangesAsync();
        return RedirectToPage(null, null, new { edit = userId }, "demoviewed");
    }

    public async Task<IActionResult> OnPostWelcomeAsync(string userId, string? message, bool again)
    {
        var u = await users.FindByIdAsync(userId);
        if (u?.Email is null) { Flash = "That login no longer exists."; return RedirectToPage(); }
        if (!CanManage(await LevelOfAsync(u))) { Flash = "Not saved: " + NotYours; return RedirectToPage(null, new { edit = userId }); }
        var old = await Welcome.GetAsync(db, u.Id);
        await Welcome.SaveAsync(db, u.Id, message, again, User.Identity?.Name);
        var now = await Welcome.GetAsync(db, u.Id);
        var said = new List<string>();
        if (old?.Message != now?.Message) said.Add(now?.Message is null ? "generic welcome" : "custom welcome message");
        if (again && old?.SeenUtc is not null) said.Add("shows again at their next visit");
        Log($"(welcome) {u.Email}: {(said.Count > 0 ? string.Join("; ", said) : "saved, no change")}");
        await db.SaveChangesAsync();
        Flash = said.Count > 0 ? $"Welcome for {u.Email}: {string.Join(", ", said)}." : "Nothing changed.";
        return RedirectToPage(null, new { edit = u.Id });
    }

    public async Task<IActionResult> OnPostSaveAsync(string userId, string? email, string? userName, string? company, DateTime? expires,
                                                     string? notes, Level level)
    {
        var u = await users.FindByIdAsync(userId);
        if (u?.Email is null) { Flash = "That login no longer exists."; return RedirectToPage(); }
        if (!CanManage(await LevelOfAsync(u)) || !CanManage(level)) return Back("Not saved: " + NotYours);
        var said = new List<string>();
        var oldEmail = u.Email;
        email = (email ?? "").Trim();
        userName = (userName ?? "").Trim();
        if (userName.Length == 0) userName = email;   // no sign-in name = they sign in with their email

        if (!string.Equals(email, oldEmail, StringComparison.OrdinalIgnoreCase))
        {
            if (!new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(email) || !email.Contains('@'))
                return Back("Not saved: that isn't an email address.");
            if (await users.FindByEmailAsync(email) is not null) return Back($"Not saved: {email} already has a login.");
            var r = await users.SetEmailAsync(u, email);
            if (!r.Succeeded) return Back("Not saved: " + string.Join(" ", r.Errors.Select(e => e.Description)));
            await users.ConfirmEmailAsync(u, await users.GenerateEmailConfirmationTokenAsync(u));   // the owner typed it; no confirm email
            said.Add($"email {oldEmail} → {email}");
        }
        if (!string.Equals(userName, u.UserName, StringComparison.Ordinal))
        {
            var r = await users.SetUserNameAsync(u, userName);
            if (!r.Succeeded) return Back("Not saved: " + string.Join(" ", r.Errors.Select(e => e.Description)));
            said.Add(string.Equals(userName, email, StringComparison.OrdinalIgnoreCase) ? "signs in with their email" : $"sign-in name “{userName}”");
        }

        company = (company ?? "").Trim();
        notes = (notes ?? "").Trim();
        var p = await db.Partners.FindAsync(u.Id);
        var expUtc = expires?.Date.AddDays(1).AddSeconds(-1).ToUniversalTime();   // access lasts to the end of that day
        if (p is null && (company.Length > 0 || expires is not null || notes.Length > 0))
        {
            p = new PartnerAccess { UserId = u.Id };
            db.Partners.Add(p);
        }
        if (p is not null)
        {
            var c = company.Length > 0 ? company[..Math.Min(160, company.Length)] : (p.Company.Length > 0 ? p.Company : email);
            var n = notes.Length > 0 ? notes[..Math.Min(1000, notes.Length)] : null;
            if (c != p.Company) { said.Add($"company “{c}”"); p.Company = c; }
            if (p.ExpiresUtc?.ToLocalTime().Date != expires?.Date) { said.Add(expires is null ? "no end date" : $"access ends {expires:yyyy-MM-dd}"); p.ExpiresUtc = expUtc; }
            if (n != p.Notes) { said.Add("notes"); p.Notes = n; }
        }
        var line = $"(user) {email}: {string.Join("; ", said)}";
        if (said.Count > 0) Log(line[..Math.Min(400, line.Length)]);
        await db.SaveChangesAsync();
        if (said.Count > 0) await users.UpdateSecurityStampAsync(u);

        var lvl = await SetLevelAsync(u, level);
        Flash = said.Count == 0 && lvl is null ? "Nothing changed." : string.Join(" ", new[] { said.Count > 0 ? $"Saved {email}: {string.Join(", ", said)}." : null, lvl }.Where(x => x is not null));
        return RedirectToPage(null, new { edit = u.Id });

        IActionResult Back(string msg) { Flash = msg; return RedirectToPage(null, new { edit = userId }); }
    }

    // ---- Reset history (owner 2026-11-21: "a reset history for a user … so it looks like they have not logged in"). For an Investor or
    // Public login: their password goes (so "Send welcome" sends the first-time email again and the one-time link is a first sign-in),
    // they are signed out everywhere, the /map welcome shows again and People's "Last used" starts blank. Nothing is deleted from the
    // records: AccessLogs, partner visits, offers, requests and chat stay; the reset's time goes in UserHistoryReset (plain SQL, never
    // synced) and People ignores older signs of use. Logged on Activity.
    static bool resetMade;
    public sealed record ResetRow(string UserId, DateTime ResetUtc);
    static async Task EnsureResetAsync(AppDbContext db)
    {
        if (resetMade) return;
        await db.Database.ExecuteSqlRawAsync(db.Database.IsSqlServer()
            ? "IF OBJECT_ID('dbo.UserHistoryReset') IS NULL CREATE TABLE dbo.UserHistoryReset (UserId nvarchar(450) NOT NULL PRIMARY KEY, ResetUtc datetime2 NOT NULL, ResetBy nvarchar(256) NULL)"
            : "CREATE TABLE IF NOT EXISTS UserHistoryReset (UserId TEXT NOT NULL PRIMARY KEY, ResetUtc TEXT NOT NULL, ResetBy TEXT NULL)");
        resetMade = true;
    }
    static async Task<Dictionary<string, DateTime>> ResetsAsync(AppDbContext db)
    {
        try { await EnsureResetAsync(db); return (await db.Database.SqlQuery<ResetRow>($"SELECT UserId, ResetUtc FROM UserHistoryReset").ToListAsync()).ToDictionary(r => r.UserId, r => r.ResetUtc); }
        catch { return new(); }
    }
    public DateTime? ResetUtc { get; private set; }

    public async Task<IActionResult> OnPostResetHistoryAsync(string userId, string? back)
    {
        var u = await users.FindByIdAsync(userId);
        if (u?.Email is null) { Flash = "That login no longer exists."; return RedirectToPage(); }
        var lvl = await LevelOfAsync(u);
        if (lvl is not (Level.Investor or Level.Public)) { Flash = "Reset history is for Investor and Public logins only."; return RedirectToPage(null, new { edit = userId }); }
        if (u.Id == users.GetUserId(User)) { Flash = "You can't reset your own login."; return RedirectToPage(null, new { edit = userId }); }
        var done = new List<string>();
        if (await users.HasPasswordAsync(u) && (await users.RemovePasswordAsync(u)).Succeeded) done.Add("password removed");
        await users.ResetAccessFailedCountAsync(u);
        await users.UpdateSecurityStampAsync(u);   // (signed out on every device)
        done.Add("signed out everywhere");
        var now = DateTime.UtcNow;
        await LastUsed.EnsureAsync(db);
        await db.Database.ExecuteSqlAsync($"DELETE FROM UserLastUsed WHERE UserId = {u.Id}");
        await Welcome.EnsureAsync(db);
        if (await db.Database.ExecuteSqlAsync($"UPDATE UserWelcome SET SeenUtc = NULL WHERE UserId = {u.Id} AND SeenUtc IS NOT NULL") > 0) done.Add("/map welcome shows again");
        if (await db.Database.ExecuteSqlAsync($"UPDATE UserWelcome SET DemoUtc = NULL, DemoHow = NULL WHERE UserId = {u.Id} AND DemoUtc IS NOT NULL") > 0) done.Add("Demo viewed off");
        await EnsureResetAsync(db);
        var by = User.Identity?.Name;
        if (await db.Database.ExecuteSqlAsync($"UPDATE UserHistoryReset SET ResetUtc = {now}, ResetBy = {by} WHERE UserId = {u.Id}") == 0)
            await db.Database.ExecuteSqlAsync($"INSERT INTO UserHistoryReset (UserId, ResetUtc, ResetBy) VALUES ({u.Id}, {now}, {by})");
        Log($"(history reset) {u.Email}: {string.Join("; ", done)}");
        await db.SaveChangesAsync();
        Flash = $"History reset for {u.Email}: {string.Join(", ", done)}. They now look like a new login – use “Send welcome” on the live site, or Copy link.";
        if (back == "activity") return Redirect("/Admin/Activity?who=" + Uri.EscapeDataString(u.Email));   // (the Activity page's button)
        return RedirectToPage(null, new { edit = u.Id });
    }

    /// <summary>Set password (owner 2026-10-24: "can admin set the password in the admin panel"): the same as Admin › Passwords
    /// (<see cref="PasswordsModel.SetPasswordAsync"/>), from the Edit view.</summary>
    public async Task<IActionResult> OnPostPasswordAsync(string userId, string? newPassword, string? confirmPassword)
    {
        var u = await users.FindByIdAsync(userId);
        if (u?.Email is null) { Flash = "That login no longer exists."; return RedirectToPage(); }
        // result shown beside the form, not at the top of the page (owner 2026-11-22: "I don't think the password is setting")
        PwFlash = await PasswordsModel.SetPasswordAsync(db, users, User, HttpContext, u, newPassword, confirmPassword);
        return RedirectToPage(null, null, new { edit = userId }, "setpw");
    }

    async Task<string> LinkAsync(IdentityUser u) =>
        $"{Site}/Account/SetPassword?uid={Uri.EscapeDataString(u.Id)}&code={Uri.EscapeDataString(await LongLinkTokenProvider.MakeAsync(users, u))}";

    /// <summary>Back to where the click came from: the edit view (its form sends "edit") or the person's row in the list.</summary>
    IActionResult Done(IdentityUser u) => string.IsNullOrEmpty(Edit) ? RedirectToPage(null, null, KeepRoute(), "u-" + u.Id) : RedirectToPage(null, new { edit = Edit });

    void Log(string what) =>
        db.AccessLogs.Add(new AccessLog { UserName = User.Identity?.Name, Path = what, Ip = SignInSecurity.ClientIp(HttpContext) });

    public async Task<IActionResult> OnPostSendAsync(string userId)
    {
        var u = await users.FindByIdAsync(userId);
        if (u?.Email is null) { Flash = "That login no longer exists."; return RedirectToPage(); }
        var lv = await LevelOfAsync(u);
        Flash = CanManage(lv) ? await SendAsync(u, lv) : NotYours;
        return RedirectToPage(null, null, KeepRoute(), "u-" + u.Id);
    }

    /// <summary>Sends the sign-in email and says what happened (for the page's message).</summary>
    async Task<string> SendAsync(IdentityUser u, Level level)
    {
        if (level == Level.Public) return $"{u.Email} is Public (locked) – set a level first, then send.";
        if (OnThisPc) return "Not sent: a link made on this PC only works on this PC. Send it from the website people sign in to (orebrain.ca for now).";
        var first = !await users.HasPasswordAsync(u);
        var (text, html) = SignInEmail(u, level, first, await LinkAsync(u), Site, SiteSettings.Now,
                                       PartnerTracking.For(Site, u.Email!, first ? "welcome" : "signin"));
        var sent = await mail.SendTextAsync([u.Email!], first ? "Welcome to Ore Brain – choose your password" : "How to sign in to Ore Brain",
                                            text, html: html);
        if (sent)
        {
            Log($"{SentTag}{u.Email}: {(first ? "welcome, choose your password" : "how to sign in")}");
            await db.SaveChangesAsync();
        }
        return sent ? $"Sent to {u.Email}: {(first ? "a welcome with a “Choose your password” link" : "how to sign in, with a “Set a new password” link")} (works once, for 30 days)."
                    : $"Not sent to {u.Email} ({mail.LastError}). Use “Copy link” and send it yourself.";
    }

    /// <summary>Create user (owner 2026-10-24: "we need create user here"): a login with no password at the chosen level; with "send" ticked
    /// the welcome email goes at once, so they choose their own password. Investors get their company on People.</summary>
    public async Task<IActionResult> OnPostCreateAsync(string? email, string? company, Level level, bool send)
    {
        email = (email ?? "").Trim();
        if (!IsEmail(email))
        { Flash = "Not created: that isn't an email address."; return RedirectToPage(null, null, KeepRoute(), "quickadd"); }
        if (level == Level.Public) { Flash = "Not created: pick Investor, Admin or Super admin (Public needs no login)."; return RedirectToPage(null, null, KeepRoute(), "quickadd"); }
        if (!CanManage(level)) { Flash = "Not created: only the Super admin makes Admin and Super admin logins."; return RedirectToPage(null, null, KeepRoute(), "quickadd"); }
        if (await users.FindByEmailAsync(email) is { } had) { Flash = $"{email} already has a login – change its level in the list."; return RedirectToPage(null, null, KeepRoute("all"), "u-" + had.Id); }

        var (u, err) = await MakeLoginAsync(email, company, level);
        if (u is null) { Flash = "Not created: " + err; return RedirectToPage(null, null, KeepRoute(), "quickadd"); }
        Flash = $"Login made for {email} ({Label(level)}), no password yet. " + (send ? await SendAsync(u, level) : "Use “Send sign-in email” or “Copy link” in the ⋯ menu when you're ready.");
        // a new login has no password yet, so it lands under Needs attention
        return RedirectToPage(null, null, KeepRoute("attention"), "u-" + u.Id);
    }

    static bool IsEmail(string s) => new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(s) && s.Contains('@');

    /// <summary>The login itself, with no password: UserName = Email (the username column stays as a backup and is never shown), roles by
    /// level (Public = none and locked), and an Investor's company on People. Logged on Activity.</summary>
    async Task<(IdentityUser? User, string? Error)> MakeLoginAsync(string email, string? company, Level level)
    {
        var u = new IdentityUser { UserName = email, Email = email, EmailConfirmed = true };
        var res = await users.CreateAsync(u);
        if (!res.Succeeded) return (null, string.Join(" ", res.Errors.Select(e => e.Description)));
        if (level == Level.Public)
        {
            await users.SetLockoutEnabledAsync(u, true);
            await users.SetLockoutEndDateAsync(u, DateTimeOffset.MaxValue);
        }
        else await users.AddToRolesAsync(u, level switch
        {
            Level.Super => [Seeder.SuperRole, Seeder.AdminRole, Seeder.DataRoomRole],
            Level.Admin => [Seeder.AdminRole, Seeder.DataRoomRole],
            _ => [Seeder.DataRoomRole],
        });
        company = (company ?? "").Trim();
        if (level == Level.Investor)
            db.Partners.Add(new PartnerAccess { UserId = u.Id, Company = company.Length > 0 ? company[..Math.Min(160, company.Length)] : email,
                                                Notes = $"Made on Admin › People by {User.Identity?.Name}, {DateTime.Now:yyyy-MM-dd}" });
        Log($"(level) {email}: new login → {Label(level)}");
        await db.SaveChangesAsync();
        return (u, null);
    }

    /// <summary>Emails typed or pasted in the Invite tab: one per line, or split by commas / semicolons; "Name &lt;a@b&gt;" keeps the address.</summary>
    static List<string> Tokens(string? raw) =>
        System.Text.RegularExpressions.Regex.Split(raw ?? "", @"[\r\n,;]+").Select(t => t.Trim()).Where(t => t.Length > 0)
            .Select(t => System.Text.RegularExpressions.Regex.Match(t, @"<([^<>]+)>") is { Success: true } m ? m.Groups[1].Value.Trim() : t)
            .Take(500).ToList();

    /// <summary>new / exists (already a login) / invalid (not an email) / dup (same address earlier in the list). Only the lookup hits the database.</summary>
    async Task<List<(string Text, string Status)>> ClassifyAsync(string? raw)
    {
        var toks = Tokens(raw);
        var norm = toks.Where(IsEmail).Select(t => users.NormalizeEmail(t)!).Distinct().ToList();
        var have = (await users.Users.Where(u => norm.Contains(u.NormalizedEmail!)).Select(u => u.NormalizedEmail!).ToListAsync()).ToHashSet();
        var seen = new HashSet<string>();
        var list = new List<(string, string)>();
        foreach (var t in toks)
        {
            if (!IsEmail(t)) { list.Add((t, "invalid")); continue; }
            var n = users.NormalizeEmail(t)!;
            list.Add((t, !seen.Add(n) ? "dup" : have.Contains(n) ? "exists" : "new"));
        }
        return list;
    }

    /// <summary>The Invite tab's "Check before sending" column.</summary>
    public async Task<IActionResult> OnPostCheckEmailsAsync(string? raw)
    {
        var items = await ClassifyAsync(raw);
        return new JsonResult(new { items = items.Select(i => new { text = i.Text, status = i.Status }), newCount = items.Count(i => i.Status == "new") });
    }

    /// <summary>Invite tab: a login for every "new" line. Investor or Public only – checked here, whatever the form posts.</summary>
    public async Task<IActionResult> OnPostInviteManyAsync(string? raw, string? company, string? level, bool sendEmail)
    {
        if (level is null || !BulkAllowedLevels.Contains(level)) return BadRequest("Lists can only be Investor or Public.");
        var lv = Enum.Parse<Level>(level);
        var fresh = (await ClassifyAsync(raw)).Where(i => i.Status == "new").Select(i => i.Text).ToList();
        int made = 0, sent = 0; var failed = new List<string>();
        foreach (var email in fresh)
        {
            var (u, err) = await MakeLoginAsync(email, company, lv);
            if (u is null) { failed.Add($"{email} ({err})"); continue; }
            made++;
            if (sendEmail && lv == Level.Investor && (await SendAsync(u, lv)).StartsWith("Sent")) sent++;
        }
        Flash = $"Invited {made} {(lv == Level.Public ? "locked (Public)" : "investor")} login{(made == 1 ? "" : "s")}."
              + (lv == Level.Investor ? (sendEmail ? $" Welcome emails sent: {sent}." + (OnThisPc && sent < made ? " (Emails can't be sent from this PC – use Copy link, or invite from the live site.)" : "")
                                                   : " No emails sent – use “Send sign-in email” or “Copy link” in the ⋯ menu.") : "")
              + (failed.Count > 0 ? $" Not made: {string.Join("; ", failed.Take(3))}." : "")
              + " New logins are under Needs attention until they set a password.";
        return RedirectToPage(null, null, new { status = lv == Level.Public ? "locked" : "attention" });
    }

    /// <summary>Delete user (owner 2026-10-29: "Need to be able to delete user"): removes the login for good – its roles, tokens and
    /// data-room access go with it (cascade), its /map picks are removed, applications, mailing rows and visit history stay with the
    /// user id cleared. Not yourself, not the last Super admin, and not anyone who sent an offer (offers are kept – set them to Public).</summary>
    public async Task<IActionResult> OnPostDeleteAsync(string userId)
    {
        var u = await users.FindByIdAsync(userId);
        if (u is null) { Flash = "That login no longer exists."; return RedirectToPage(); }
        var who = u.Email ?? u.UserName ?? u.Id;
        if (!IsSuper) Flash = "Only the Super admin deletes logins – set them to Public instead, which locks the login.";
        else if (u.Id == users.GetUserId(User)) Flash = "You can't delete your own login.";
        else if (await LevelOfAsync(u) == Level.Super && (await users.GetUsersInRoleAsync(Seeder.SuperRole)).Count(s => !(s.LockoutEnd > DateTimeOffset.UtcNow)) <= 1)
            Flash = $"{who} is the last Super admin – make someone else Super admin first.";
        else
        {
            var r = await users.DeleteAsync(u);
            if (!r.Succeeded) Flash = $"Not deleted: {string.Join(" ", r.Errors.Select(e => e.Description))}";
            else
            {
                Log($"(user deleted) {who}");
                await db.SaveChangesAsync();
                Flash = $"Deleted the login {who}.";
                return RedirectToPage();
            }
        }
        return Done(u);
    }

    public async Task<IActionResult> OnPostLinkAsync(string userId)
    {
        var u = await users.FindByIdAsync(userId);
        // the list's Copy link asks with fetch and puts the link on the clipboard and under the person's row (owner 2026-11-02)
        var asked = Request.Headers["X-KG-Fetch"] == "1";
        if (u?.Email is null)
        {
            if (asked) return new JsonResult(new { error = "That login no longer exists." });
            Flash = "That login no longer exists."; return RedirectToPage();
        }
        if (!CanManage(await LevelOfAsync(u)))
        {
            if (asked) return new JsonResult(new { error = NotYours });
            Flash = NotYours;
            return Done(u);
        }
        if (await LevelOfAsync(u) == Level.Public)
        {
            if (asked) return new JsonResult(new { error = $"{u.Email} is Public (locked) – set a level first." });
            Flash = $"{u.Email} is Public (locked) – set a level first.";
            return Done(u);
        }
        var link = await LinkAsync(u);
        Log($"(link copied) {u.Email}");
        await db.SaveChangesAsync();
        if (asked) return new JsonResult(new { link, email = u.Email });
        LinkShown = link;
        LinkFor = u.Email;
        return Done(u);
    }

    /// <summary>The one sign-in email: a welcome while the login has no password, otherwise how to sign in. Both carry the one-time
    /// set-password link; the level says what they'll see.</summary>
    public static (string Text, string Html) SignInEmail(IdentityUser u, Level level, bool first, string link, string site,
                                                         SiteSettings.Values contact, EmailTrack? track = null)
    {
        var login = $"{site}/Account/Login";
        var rows = new List<EmailRow> { new("Sign-in page", login, login), new("Sign in as", u.Email) };
        if (!string.IsNullOrEmpty(u.UserName) && !string.Equals(u.UserName, u.Email, StringComparison.OrdinalIgnoreCase))
            rows.Add(new("Or your sign-in name", u.UserName));
        rows.Add(new("Questions", contact.Email, "mailto:" + contact.Email));
        rows.Add(new("Phone", contact.Phone, contact.PhoneTel));
        var badge = level == Level.Investor ? "Investor access" : "Owner access";
        var e = first
            ? new EmailLayout("Ore Brain", "Welcome to Ore Brain")
              {
                  Badge = badge, Track = track,
                  Preheader = "Your sign-in to orebrain.ca is ready – choose your password.",
                  Why = "You got this because the Ore Brain team gave you a sign-in on orebrain.ca. Reply to this email to reach them.",
              }
              .Text("Ore Brain is an AI map of Ontario's exploration record. Your sign-in is ready: choose your password with the button below (the link works once, within 30 days), then sign in with this email address.")
              .Button(link, "Choose your password", $"Then sign in at {login}")
            : new EmailLayout("Ore Brain", "How to sign in")
              {
                  Badge = badge, Track = track,
                  Preheader = "Your sign-in details for orebrain.ca.",
                  Why = "You got this because the Ore Brain team sent you your sign-in details. Reply to this email to reach them.",
              }
              .Text("Sign in on the sign-in page with your email address and your password. Forgotten it? Set a new one with the button below (the link works once, within 30 days).")
              .Button(link, "Set a new password", "Only if you've forgotten it – your current password keeps working until you change it");
        return e.Heading("What you'll see")
            .Text(level == Level.Investor
                ? "The full Ore Brain map and your highlight set's private documents."
                : "The Owner view of the Ore Brain map and the site's Admin pages.")
            .Rows(rows).Build();
    }
}
