using System.Security.Claims;
using System.Text.Json;
using OreBrain.Data;
using Microsoft.EntityFrameworkCore;

namespace OreBrain.Services;

/// <summary>First-visit welcome on /map (owner 2026-11-20, "When you login for the first time go the demo screen with a generic
/// 'Welcome' demo message OR … a custom welcome to the login itself – Welcome Stardust you will find…"; "Both: generic + custom").
/// An investor's first /map visit after signing in opens the map as it starts (demo on) with a welcome box: their own message if an
/// Admin wrote one on Admin › People › Edit, else the generic one below. Closing the box marks it seen, once per login.
/// One plain-SQL row per login (<c>UserWelcome</c>: UserId, Message, SeenUtc, UpdatedUtc, UpdatedBy) – like <see cref="LastUsed"/>.
/// Never synced: it is set and seen on the site the investor signs in to (DataSync.NotSynced).</summary>
public static class Welcome
{
    static volatile bool made;
    const string Header = "X-KG-View";   // (as MapAccess: a cross-site form can't send it)
    public const int MaxLength = 2000;

    /// <summary>The generic welcome (no custom message). {name} = their company, else "".</summary>
    const string GenericTitle = "Welcome to Ore Brain";
    const string GenericBody =
        "This is Ore Brain, an AI map of Ontario's exploration record.\n" +
        "Questions? Press Ask at any time.";

    public static async Task EnsureAsync(AppDbContext db)
    {
        if (made) return;
        await db.Database.ExecuteSqlRawAsync(db.Database.IsSqlServer()
            ? "IF OBJECT_ID('dbo.UserWelcome') IS NULL CREATE TABLE dbo.UserWelcome (UserId nvarchar(450) NOT NULL PRIMARY KEY, Message nvarchar(2000) NULL, SeenUtc datetime2 NULL, UpdatedUtc datetime2 NULL, UpdatedBy nvarchar(256) NULL)"
            : "CREATE TABLE IF NOT EXISTS UserWelcome (UserId TEXT NOT NULL PRIMARY KEY, Message TEXT NULL, SeenUtc TEXT NULL, UpdatedUtc TEXT NULL, UpdatedBy TEXT NULL)");
        // "Demo viewed" (owner 2026-11-22, "It stays untoggled until they get through all 24 or so pages or they click skip demo"):
        // DemoUtc = when, DemoHow = finished / skipped / set by <Admin>. Added columns only – the old build ignores them.
        if (db.Database.IsSqlServer())
            await db.Database.ExecuteSqlRawAsync(
                "IF COL_LENGTH('dbo.UserWelcome','DemoUtc') IS NULL ALTER TABLE dbo.UserWelcome ADD DemoUtc datetime2 NULL, DemoHow nvarchar(300) NULL");
        else
            foreach (var c in new[] { "DemoUtc TEXT NULL", "DemoHow TEXT NULL" })
                try { await db.Database.ExecuteSqlRawAsync("ALTER TABLE UserWelcome ADD COLUMN " + c); } catch { }   // (already there)
        // their own start layers (owner 2026-12-09, "the picker doesn't yet show each investor's own start layers"): StartQ = the map's
        // address part (v, e, n, z, cam, only=) an Admin saved from /map's "which investor" picker; StartUtc / StartBy = when and who.
        if (db.Database.IsSqlServer())
            await db.Database.ExecuteSqlRawAsync(
                "IF COL_LENGTH('dbo.UserWelcome','StartQ') IS NULL ALTER TABLE dbo.UserWelcome ADD StartQ nvarchar(2000) NULL, StartUtc datetime2 NULL, StartBy nvarchar(256) NULL");
        else
            foreach (var c in new[] { "StartQ TEXT NULL", "StartUtc TEXT NULL", "StartBy TEXT NULL" })
                try { await db.Database.ExecuteSqlRawAsync("ALTER TABLE UserWelcome ADD COLUMN " + c); } catch { }   // (already there)
        made = true;
    }

    public record Row(string UserId, string? Message, DateTime? SeenUtc, DateTime? UpdatedUtc, string? UpdatedBy, DateTime? DemoUtc, string? DemoHow,
                      string? StartQ, DateTime? StartUtc, string? StartBy);

    public static async Task<Row?> GetAsync(AppDbContext db, string userId)
    {
        try
        {
            await EnsureAsync(db);
            return (await db.Database.SqlQuery<Row>($"SELECT UserId, Message, SeenUtc, UpdatedUtc, UpdatedBy, DemoUtc, DemoHow, StartQ, StartUtc, StartBy FROM UserWelcome WHERE UserId = {userId}").ToListAsync()).FirstOrDefault();
        }
        catch { return null; }
    }

    /// <summary>Sets or clears "Demo viewed" for a login (<paramref name="how"/> null = clear).</summary>
    public static async Task SetDemoAsync(AppDbContext db, string userId, string? how)
    {
        await EnsureAsync(db);
        DateTime? when = how is null ? null : DateTime.UtcNow;
        if (await db.Database.ExecuteSqlAsync($"UPDATE UserWelcome SET DemoUtc = {when}, DemoHow = {how} WHERE UserId = {userId}") == 0 && how is not null)
            await db.Database.ExecuteSqlAsync($"INSERT INTO UserWelcome (UserId, DemoUtc, DemoHow) VALUES ({userId}, {when}, {how})");
    }

    /// <summary>Admin › People › Edit: save the custom message (blank = the generic one); <paramref name="again"/> shows it at their next visit.</summary>
    public static async Task SaveAsync(AppDbContext db, string userId, string? message, bool again, string? by)
    {
        await EnsureAsync(db);
        message = (message ?? "").Replace("\r\n", "\n").Trim();
        if (message.Length > MaxLength) message = message[..MaxLength];
        var msg = message.Length > 0 ? message : null;
        var now = DateTime.UtcNow;
        var old = await GetAsync(db, userId);
        var seen = again ? null : old?.SeenUtc;
        if (old is null)
            await db.Database.ExecuteSqlAsync($"INSERT INTO UserWelcome (UserId, Message, SeenUtc, UpdatedUtc, UpdatedBy) VALUES ({userId}, {msg}, {seen}, {now}, {by})");
        else
            await db.Database.ExecuteSqlAsync($"UPDATE UserWelcome SET Message = {msg}, SeenUtc = {seen}, UpdatedUtc = {now}, UpdatedBy = {by} WHERE UserId = {userId}");
    }

    static async Task MarkSeenAsync(AppDbContext db, string userId)
    {
        await EnsureAsync(db);
        var now = DateTime.UtcNow;
        if (db.Database.IsSqlServer())
            await db.Database.ExecuteSqlAsync($"""
                UPDATE dbo.UserWelcome SET SeenUtc = {now} WHERE UserId = {userId};
                IF @@ROWCOUNT = 0 INSERT INTO dbo.UserWelcome (UserId, SeenUtc) VALUES ({userId}, {now});
                """);
        else if (await GetAsync(db, userId) is null)
            await db.Database.ExecuteSqlAsync($"INSERT INTO UserWelcome (UserId, SeenUtc) VALUES ({userId}, {now})");
        else
            await db.Database.ExecuteSqlAsync($"UPDATE UserWelcome SET SeenUtc = {now} WHERE UserId = {userId}");
    }

    // ---------- Their own start layers (owner 2026-12-09) ----------
    // An Admin in /map's Investor view picks an investor (?as=<email>), sets the map up – view, place, layers – and presses ★ Save as their
    // start. That investor's map then opens that way: on their first visit after it was saved (once per browser, so the layers they pick
    // themselves are remembered as before), and whenever the address has no place or layers of its own. Layers their level can't see are
    // simply not drawn. The Admin's picker always opens with that investor's start, and shows their welcome.

    static readonly System.Text.RegularExpressions.Regex Num = new(@"^-?\d{1,8}(\.\d{1,4})?$"), Cam = new(@"^-?\d{1,3},-?\d{1,3}$"),
        Keys = new(@"^[A-Za-z0-9_]{1,60}(,[A-Za-z0-9_]{1,60}){0,199}$");

    /// <summary>A start address cleaned to the keys the map reads at its start: v (2d, 3d, geol), e, n, z, cam and only= (layer keys).
    /// Null when it has no layers.</summary>
    public static string? CleanStart(string? q)
    {
        if (string.IsNullOrWhiteSpace(q) || q.Length > 4000) return null;
        var p = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(q.TrimStart('?'));
        string? Get(string k) => p.TryGetValue(k, out var v) ? v.ToString().Trim() : null;
        var only = Get("only");
        if (only is null || !Keys.IsMatch(only)) return null;
        var o = new List<string>();
        if (Get("v") is "2d" or "3d" or "geol") o.Add("v=" + Get("v"));
        foreach (var k in new[] { "e", "n", "z" }) if (Get(k) is { } x && Num.IsMatch(x)) o.Add(k + "=" + x);
        if (Get("cam") is { } c && Cam.IsMatch(c)) o.Add("cam=" + c);
        o.Add("only=" + only);
        var s = string.Join("&", o);
        return s.Length <= 2000 ? s : null;
    }

    /// <summary>Saves (or with <paramref name="q"/> null, clears) a login's start layers.</summary>
    public static async Task SaveStartAsync(AppDbContext db, string userId, string? q, string? by)
    {
        await EnsureAsync(db);
        DateTime? when = q is null ? null : DateTime.UtcNow;
        var b = q is null ? null : by;
        if (await db.Database.ExecuteSqlAsync($"UPDATE UserWelcome SET StartQ = {q}, StartUtc = {when}, StartBy = {b} WHERE UserId = {userId}") == 0 && q is not null)
            await db.Database.ExecuteSqlAsync($"INSERT INTO UserWelcome (UserId, StartQ, StartUtc, StartBy) VALUES ({userId}, {q}, {when}, {b})");
    }

    /// <summary>The login with this email (any case), or null.</summary>
    public static async Task<string?> UserIdByEmailAsync(AppDbContext db, string? email)
    {
        if (string.IsNullOrWhiteSpace(email)) return null;
        var n = email.Trim().ToUpperInvariant();
        return await db.Users.AsNoTracking().Where(u => u.NormalizedEmail == n).Select(u => u.Id).FirstOrDefaultAsync();
    }

    /// <summary>The emails (lower case) of the logins that have start layers – the picker marks them.</summary>
    public static async Task<HashSet<string>> EmailsWithStartAsync(AppDbContext db)
    {
        try
        {
            await EnsureAsync(db);
            var ids = await db.Database.SqlQuery<string>($"SELECT UserId AS Value FROM UserWelcome WHERE StartQ IS NOT NULL").ToListAsync();
            var emails = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id) && u.Email != null).Select(u => u.Email!).ToListAsync();
            return emails.Select(e => e.Trim().ToLowerInvariant()).ToHashSet();
        }
        catch { return new(); }
    }

    /// <summary>The start for this page, or "null": a signed-in investor's own, or – for an Admin – the investor picked in /map's picker
    /// (<paramref name="previewAs"/>) or previewed from Admin › People (?welcome=&lt;user id&gt;). { q, stamp, who, preview }: the page
    /// applies q only when its address has no place or layers, and (not a preview) once per browser per stamp.</summary>
    public static async Task<string> StartJsAsync(AppDbContext db, HttpContext http, string? previewAs)
    {
        try
        {
            var u = http.User;
            var me = u.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrEmpty(me)) return "null";
            string? who = null; var preview = false;
            if (IsAdmin(u))
            {
                var ask = http.Request.Query["welcome"].ToString();
                who = previewAs is not null ? await UserIdByEmailAsync(db, previewAs) : ask.Length > 1 && ask != "1" ? ask : null;
                preview = who is not null;
            }
            else if (IsInvestor(u)) who = me;
            if (who is null) return "null";
            var row = await GetAsync(db, who);
            if (row?.StartQ is not { Length: > 0 } q) return "null";
            var opts = new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.Default };
            return JsonSerializer.Serialize(new { q, stamp = (row.StartUtc ?? DateTime.MinValue).Ticks.ToString(), who = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(who)))[..12], preview }, opts);
        }
        catch { return "null"; }
    }

    /// <summary>A signed-in investor's own start address (no "?"), or null – /map/start opens it in place of everyone's start view.</summary>
    public static async Task<string?> OwnStartAsync(AppDbContext db, ClaimsPrincipal u)
    {
        try
        {
            if (!IsInvestor(u) || u.FindFirstValue(ClaimTypes.NameIdentifier) is not { Length: > 0 } me) return null;
            return (await GetAsync(db, me))?.StartQ is { Length: > 0 } q ? q : null;
        }
        catch { return null; }
    }

    static bool IsInvestor(ClaimsPrincipal u) => u.Identity?.IsAuthenticated == true && u.IsInRole(Seeder.DataRoomRole) && !u.IsInRole(Seeder.AdminRole);
    static bool IsAdmin(ClaimsPrincipal u) => u.Identity?.IsAuthenticated == true && u.IsInRole(Seeder.AdminRole);

    /// <summary>The welcome as a title + body, from a custom message (first line = title) or the generic one.</summary>
    public static (string Title, string Body, bool Custom) Text(string? message, string? company)
    {
        if (!string.IsNullOrWhiteSpace(message))
        {
            var lines = message.Replace("\r\n", "\n").Trim().Split('\n', 2);
            return (lines[0].Trim(), lines.Length > 1 ? lines[1].Trim() : "", true);
        }
        var c = (company ?? "").Trim();
        return (c.Length > 0 && !c.Contains('@') ? $"Welcome, {c}" : GenericTitle, GenericBody, false);
    }

    /// <summary>KGMAP.welcome on /map: { title, body, custom, preview, auto } for every visitor – the rail's ▶ Demo opens it any time
    /// (owner 2026-11-20, "it just brings up the demo"). <c>auto</c> = it opens by itself: an investor until they close it once,
    /// <c>?welcome=1</c> (the signed-in visitor's own again), or an Admin's <c>?welcome=&lt;user id&gt;</c> preview of that login
    /// (never marked seen). Visitors who aren't signed in get the generic text and no auto.</summary>
    public static async Task<string> JsAsync(AppDbContext db, HttpContext http, string? previewAs = null)
    {
        var opts = new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.Default };
        var (gt, gb, _) = Text(null, null);
        var generic = JsonSerializer.Serialize(new { title = gt, body = gb, custom = false, preview = false, auto = false }, opts);
        try
        {
            var u = http.User;
            var me = u.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrEmpty(me)) return generic;
            var ask = http.Request.Query["welcome"].ToString();
            string who = me; var preview = false;
            if (ask.Length > 1 && ask != "as" && IsAdmin(u)) { who = ask; preview = true; }
            // (/map's "which investor" picker, owner 2026-12-09: that investor's own welcome – ▶ Demo shows it; it opens by itself just
            // after the pick, which adds welcome=as. An email with no login yet keeps the generic text.)
            var picked = false;
            if (previewAs is not null && IsAdmin(u) && await UserIdByEmailAsync(db, previewAs) is { } pid) { who = pid; preview = true; picked = true; }
            var row = await GetAsync(db, who);
            var auto = (preview && (!picked || ask == "as")) || ask == "1" || (IsInvestor(u) && row?.SeenUtc is null);
            var company = (await db.Partners.AsNoTracking().FirstOrDefaultAsync(p => p.UserId == who))?.Company;
            var (title, body, custom) = Text(row?.Message, company);
            return JsonSerializer.Serialize(new { title, body, custom, preview, auto }, opts);
        }
        catch { return generic; }
    }

    /// <summary>POST /api/welcome/seen: the signed-in visitor closed their welcome.</summary>
    public static void MapWelcome(WebApplication app)
    {
        app.MapPost("/api/welcome/seen", async (AppDbContext db, HttpContext http) =>
        {
            if (!http.Request.Headers.ContainsKey(Header)) return Results.BadRequest();
            if (http.User.FindFirstValue(ClaimTypes.NameIdentifier) is not { Length: > 0 } id) return Results.NotFound();
            try { await MarkSeenAsync(db, id); }
            catch { try { await MarkSeenAsync(db, id); } catch { } }   // (two tabs closing at once: the second insert loses the race; its retry updates)
            return Results.Ok(new { ok = true });
        });
        // POST /api/welcome/start (owner 2026-12-09, /map's "which investor" picker – map-viewer.js): Admins save or clear an investor's
        // start layers. Body { email, q } – q null or empty clears. Only the keys the map's start reads are kept (CleanStart).
        app.MapPost("/api/welcome/start", async (AppDbContext db, HttpContext http, StartBody body) =>
        {
            if (!http.Request.Headers.ContainsKey(Header)) return Results.BadRequest();
            if (!IsAdmin(http.User)) return Results.Forbid();
            if (await UserIdByEmailAsync(db, body.Email) is not { } id) return Results.NotFound(new { error = "That investor has no login yet – a start needs one." });
            string? q = null;
            if (!string.IsNullOrWhiteSpace(body.Q) && (q = CleanStart(body.Q)) is null) return Results.BadRequest(new { error = "Nothing to save – switch some layers on first." });
            await SaveStartAsync(db, id, q, http.User.Identity?.Name);
            return Results.Ok(new { ok = true, q, utc = q is null ? null : DateTime.UtcNow.ToString("yyyy-MM-dd") });
        });
        // POST /api/welcome/demo?how=finished|skipped (kg-welcome.js): the signed-in visitor reached the last page, or pressed Skip the demo.
        // Once viewed it stays viewed: a later skip never replaces a finish. Closing part way (×, Esc, Reset) sends nothing.
        app.MapPost("/api/welcome/demo", async (AppDbContext db, HttpContext http, string? how, int? pages) =>
        {
            if (!http.Request.Headers.ContainsKey(Header)) return Results.BadRequest();
            if (http.User.FindFirstValue(ClaimTypes.NameIdentifier) is not { Length: > 0 } id) return Results.NotFound();
            if (how is not ("finished" or "skipped")) return Results.BadRequest();
            var text = how == "finished" && pages is > 0 and < 100 ? $"finished all {pages} pages" : how;
            try
            {
                var old = await GetAsync(db, id);
                if (old?.DemoUtc is null || how == "finished") await SetDemoAsync(db, id, text);
            }
            catch { }
            return Results.Ok(new { ok = true });
        });
    }

    public record StartBody(string? Email, string? Q);
}
