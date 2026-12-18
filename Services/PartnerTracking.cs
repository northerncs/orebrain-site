using System.Collections.Concurrent;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using OreBrain.Data;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace OreBrain.Services;

/// <summary>
/// Partner tracking (owner 2026-10-23: "a detailed log but not nuts – don't fill up the database"). Two plain-SQL tables:
/// <list type="bullet">
/// <item><c>PartnerEvents</c>: one small row per milestone we can't read from elsewhere – email sent / opened / clicked, password set,
/// reminders, nudges, the owners' digest. Applying, signing, enabling, sign-ins and offers come from their own tables.</item>
/// <item><c>PartnerVisits</c>: <b>one row per visit, not per click</b> – start, last activity, page and action counts, device, and a short
/// trail (repeats merged, at most 80 steps). After 12 months the trail is cleared and the totals kept.</item>
/// </list>
/// Signed-in partners are tracked by name (DataRoom role, never owners). Public visitors (owner 2026-10-23: "Partners + anonymous,
/// linked") are tracked by an anonymous cookie id only – <c>kg_v</c>, set by kg-track.js, so robots that don't run script are never
/// counted; no name, email or IP is kept. Their rows have UserId "v:&lt;id&gt;" and an empty Email until the same browser applies
/// (/partners/apply) or signs in as a partner: then <see cref="LinkAsync"/> puts the email on their earlier visits, and later
/// signed-out visits from that browser carry it too. Higher-level steps come from the pages (owner 2026-10-23: "record changing
/// lines, switching 1d 2d 3d, switching properties, every file lookup"): "view: 3D", "line: Line 24+00E", "project: …", "file: …".
/// Time on site = active time only (owner 2026-10-23, "1,2,3 … 4,5 yes"): kg-track.js sends a heartbeat each minute only while the
/// visitor has moved, clicked, typed or scrolled in the last 5 minutes, and each step adds at most 5 minutes since the one before
/// (<c>ActiveSec</c>; older rows without it count first to last activity). Totals today and lifetime, and the "very interested" flag
/// at <c>PartnerFlow:InterestedMinutes</c> (default 30). Also: the Offer page's "offer: started / sent / left without sending",
/// "pick: …" for what they select on /map (their interest profile), and where each visit came from (<c>Source</c>: the referring
/// site, a utm_source tag, or "email-…" after a tracked email's button). No emails are sent from any of this (owner: "no auto emails").
/// Email opens use a 1×1 picture
/// (Outlook blocks pictures until the reader allows them, so opens are under-counted); clicks on an email's button go through
/// /t/c/… and are counted reliably. Admin › Partners shows it all.
/// </summary>
public static class PartnerTracking
{
    /// <summary>Steps kept per visit (120 until 2026-12-07; owner: "Rebuild screens + step timing" – long visits were cut off with "…").</summary>
    public const int TrailMax = 400;
    static readonly TimeSpan VisitGap = TimeSpan.FromMinutes(30);   // quiet this long = the next request starts a new visit

    public class Event
    {
        public long Id { get; set; }
        public DateTime Utc { get; set; }
        public string Email { get; set; } = "";
        public string Kind { get; set; } = "";
        public string? Detail { get; set; }
    }

    public class Visit
    {
        public long Id { get; set; }
        public string Email { get; set; } = "";
        public string UserId { get; set; } = "";
        public DateTime StartUtc { get; set; }
        public DateTime LastUtc { get; set; }
        public int Pages { get; set; }
        public int Actions { get; set; }
        public string? Device { get; set; }
        public string? Trail { get; set; }
        /// <summary>Seconds of real activity (null on visits recorded before 2026-10-23 evening: those count first to last step).</summary>
        public int? ActiveSec { get; set; }
        /// <summary>Where the visit came from: "Google", "LinkedIn", a site's name, "email-welcome", a utm_source; null = typed or bookmarked.</summary>
        public string? Source { get; set; }
        public TimeSpan Length => ActiveSec is { } s ? TimeSpan.FromSeconds(s) : LastUtc - StartUtc;
        /// <summary>An anonymous visitor's visit (cookie id, no login) – linked to a person once <see cref="Email"/> is set.</summary>
        public bool Anonymous => UserId.StartsWith("v:");
        public List<string> Steps => RawSteps.Select(StepText).ToList();
        /// <summary>Each step with the address it happened at (since 2026-11-03; null on older steps – Admin › Activity works one out).</summary>
        public List<(string Step, string? Href)> Links => RawSteps.Select(x => (StepText(x), StepHref(x))).ToList();
        /// <summary>Each step with its address and when it happened (since 2026-12-07; null on older steps).</summary>
        public List<(string Step, string? Href, DateTime? Utc)> Timed => RawSteps.Select(x => (StepText(x), StepHref(x),
            StepSec(x) is { } sec ? StartUtc.AddSeconds(sec) : (DateTime?)null)).ToList();
        internal List<string> RawSteps => string.IsNullOrEmpty(Trail) ? [] : JsonSerializer.Deserialize<List<string>>(Trail) ?? [];
    }

    // a step may carry the address it happened at after a tab (owner 2026-11-03: "Can these be buttons that go to the page or document
    // they are looking at?"): "p:Ore Brain map\t/map?v=3d&…". Labels never hold a tab (Clean folds whitespace), so old trails read the same.
    const char HrefSep = '\t';
    // and since 2026-12-07 the seconds from the visit's start after a unit separator (owner: "Rebuild screens + step timing", for the investor
    // summary's time on each screen): "a:view: 3D\t/map?v=3d&…\u001f125". Labels and addresses never hold control characters (Clean, LocalHref).
    const char TimeSep = '\u001f';
    static string Untimed(string raw) => raw.IndexOf(TimeSep) is var i and >= 0 ? raw[..i] : raw;
    public static string StepText(string raw) { raw = Untimed(raw); return raw.IndexOf(HrefSep) is var i and >= 0 ? raw[..i] : raw; }
    public static string? StepHref(string raw) { raw = Untimed(raw); return raw.IndexOf(HrefSep) is var i and >= 0 ? raw[(i + 1)..] : null; }
    /// <summary>Seconds from the visit's start to this step, or null (a step recorded before 2026-12-07).</summary>
    public static int? StepSec(string raw) => raw.IndexOf(TimeSep) is var i and >= 0 && int.TryParse(raw[(i + 1)..], out var n) ? n : null;
    static string Timed(string step, int sec) => Untimed(step) + TimeSep + Math.Max(0, sec);
    static string WithHref(string step, string? href) => href is null ? step : step + HrefSep + href;
    /// <summary>An address on this site worth keeping with a step: starts with one "/", at most 1,500 characters (300 until 2026-12-07:
    /// 16 % of /map addresses were longer and lost their layer list).</summary>
    static string? LocalHref(string? h) => h is { Length: > 0 and <= 1500 } && h[0] == '/' && !h.StartsWith("//") && !h.StartsWith("/\\")
        && !h.Any(char.IsControl) ? h : null;

    // ---------------------------------------------------------------- tables
    static bool ready;
    static readonly SemaphoreSlim gate = new(1, 1);

    public static async Task EnsureAsync(AppDbContext db)
    {
        if (ready) return;
        await gate.WaitAsync();
        try
        {
            if (ready) return;
            if (db.Database.IsSqlServer())
            {
                await db.Database.ExecuteSqlRawAsync(
                    "IF OBJECT_ID('dbo.PartnerEvents') IS NULL BEGIN CREATE TABLE dbo.PartnerEvents (" +
                    "Id bigint IDENTITY(1,1) NOT NULL PRIMARY KEY, Utc datetime2 NOT NULL, Email nvarchar(256) NOT NULL, Kind nvarchar(30) NOT NULL, " +
                    "Detail nvarchar(300) NULL); CREATE INDEX IX_PartnerEvents_Email ON dbo.PartnerEvents (Email, Utc); END");
                // the person's account, so their history survives an e-mail change (owner 2026-10-23, Knowledge Base\96 #8). E-mail stays:
                // applicants have events before they have an account. Re-stamp for data sync so its trigger compares the new column too.
                await db.Database.ExecuteSqlRawAsync(
                    "IF COL_LENGTH('dbo.PartnerEvents', 'UserId') IS NULL BEGIN " +
                    "ALTER TABLE dbo.PartnerEvents ADD UserId nvarchar(450) NULL CONSTRAINT fk_PartnerEvents_User REFERENCES dbo.AspNetUsers (Id) ON DELETE SET NULL; " +
                    "EXEC ('CREATE INDEX IX_PartnerEvents_User ON dbo.PartnerEvents (UserId, Utc)'); " +
                    "IF OBJECT_ID('dbo.kg_sync_stamp_table', 'P') IS NOT NULL EXEC dbo.kg_sync_stamp_table N'PartnerEvents'; END");
                await db.Database.ExecuteSqlRawAsync(
                    "UPDATE e SET UserId = u.Id FROM dbo.PartnerEvents e JOIN dbo.AspNetUsers u ON u.NormalizedEmail = UPPER(e.Email) WHERE e.UserId IS NULL");
                await db.Database.ExecuteSqlRawAsync(
                    "IF OBJECT_ID('dbo.PartnerVisits') IS NULL BEGIN CREATE TABLE dbo.PartnerVisits (" +
                    "Id bigint IDENTITY(1,1) NOT NULL PRIMARY KEY, Email nvarchar(256) NOT NULL, UserId nvarchar(450) NOT NULL, StartUtc datetime2 NOT NULL, " +
                    "LastUtc datetime2 NOT NULL, Pages int NOT NULL, Actions int NOT NULL, Device nvarchar(80) NULL, Trail nvarchar(max) NULL); " +
                    "CREATE INDEX IX_PartnerVisits_Email ON dbo.PartnerVisits (Email, LastUtc); CREATE INDEX IX_PartnerVisits_Last ON dbo.PartnerVisits (LastUtc); END");
                // (anonymous visitors, 2026-10-23: their visits are found and linked by UserId)
                await db.Database.ExecuteSqlRawAsync(
                    "IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_PartnerVisits_User') CREATE INDEX IX_PartnerVisits_User ON dbo.PartnerVisits (UserId, LastUtc)");
                // active time and where the visit came from (2026-10-23 evening); re-stamp for data sync, as for PartnerEvents.UserId
                await db.Database.ExecuteSqlRawAsync(
                    "IF COL_LENGTH('dbo.PartnerVisits', 'ActiveSec') IS NULL BEGIN " +
                    "ALTER TABLE dbo.PartnerVisits ADD ActiveSec int NULL, Source nvarchar(120) NULL; " +
                    "IF OBJECT_ID('dbo.kg_sync_stamp_table', 'P') IS NOT NULL EXEC dbo.kg_sync_stamp_table N'PartnerVisits'; END");
            }
            else
            {
                await db.Database.ExecuteSqlRawAsync(
                    "CREATE TABLE IF NOT EXISTS PartnerEvents (Id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT, Utc TEXT NOT NULL, Email TEXT NOT NULL, " +
                    "Kind TEXT NOT NULL, Detail TEXT NULL, UserId TEXT NULL)");
                var conn = db.Database.GetDbConnection(); if (conn.State != System.Data.ConnectionState.Open) await conn.OpenAsync();
                await using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = "SELECT COUNT(*) FROM pragma_table_info('PartnerEvents') WHERE name = 'UserId'";
                    if (Convert.ToInt32(await cmd.ExecuteScalarAsync()) == 0) await db.Database.ExecuteSqlRawAsync("ALTER TABLE PartnerEvents ADD COLUMN UserId TEXT NULL");
                }
                await db.Database.ExecuteSqlRawAsync(
                    "CREATE TABLE IF NOT EXISTS PartnerVisits (Id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT, Email TEXT NOT NULL, UserId TEXT NOT NULL, " +
                    "StartUtc TEXT NOT NULL, LastUtc TEXT NOT NULL, Pages INTEGER NOT NULL, Actions INTEGER NOT NULL, Device TEXT NULL, Trail TEXT NULL, " +
                    "ActiveSec INTEGER NULL, Source TEXT NULL)");
                await using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = "SELECT COUNT(*) FROM pragma_table_info('PartnerVisits') WHERE name = 'ActiveSec'";
                    if (Convert.ToInt32(await cmd.ExecuteScalarAsync()) == 0)
                    {
                        await db.Database.ExecuteSqlRawAsync("ALTER TABLE PartnerVisits ADD COLUMN ActiveSec INTEGER NULL");
                        await db.Database.ExecuteSqlRawAsync("ALTER TABLE PartnerVisits ADD COLUMN Source TEXT NULL");
                    }
                }
            }
            ready = true;
        }
        finally { gate.Release(); }
    }

    static string Key(string? email) => (email ?? "").Trim().ToLowerInvariant();

    /// <summary>Adds a milestone row. Best effort: tracking never breaks the page that called it.</summary>
    public static async Task RecordAsync(AppDbContext db, string? email, string kind, string? detail = null)
    {
        if (string.IsNullOrWhiteSpace(email)) return;
        try
        {
            await EnsureAsync(db);
            var d = detail is { Length: > 300 } ? detail[..300] : detail;
            var key = Key(email);
            var uid = await AccountIdAsync(db, key);
            await db.Database.ExecuteSqlAsync($"INSERT INTO PartnerEvents (Utc, Email, UserId, Kind, Detail) VALUES ({DateTime.UtcNow}, {key}, {uid}, {kind}, {d})");
            // events from before the account existed (applied, mails, reminders) join it now
            if (uid is not null) await db.Database.ExecuteSqlAsync($"UPDATE PartnerEvents SET UserId = {uid} WHERE Email = {key} AND UserId IS NULL");
        }
        catch (Exception) { /* never let tracking fail a request */ }
    }

    public static async Task<List<Event>> EventsAsync(AppDbContext db, string? email = null)
    {
        await EnsureAsync(db);
        return email is null
            ? await db.Database.SqlQueryRaw<Event>("SELECT Id, Utc, Email, Kind, Detail FROM PartnerEvents").ToListAsync()
            // by e-mail, plus anything under the same account (history recorded before an e-mail change)
            : await db.Database.SqlQueryRaw<Event>("SELECT Id, Utc, Email, Kind, Detail FROM PartnerEvents WHERE Email = {0} OR UserId = {1}",
                                                   Key(email), (object?)await AccountIdAsync(db, Key(email)) ?? DBNull.Value).ToListAsync();
    }

    /// <summary>The account id for an e-mail, or null when the person has no account yet (Identity stores NormalizedEmail upper-case).</summary>
    static Task<string?> AccountIdAsync(AppDbContext db, string key) =>
        db.Users.Where(u => u.NormalizedEmail == key.ToUpperInvariant()).Select(u => (string?)u.Id).FirstOrDefaultAsync();

    /// <summary>Visits since <paramref name="sinceUtc"/>; the trail only when asked for (it is the one big column).</summary>
    /// <para>(owner 2026-11-21, "flag those actions as testing": a visit from our own connections – OwnerIps, Source "testing:…" – is left out
    /// unless <paramref name="testing"/>, so counts, "very interested", sources and the digest are visitors only)</para>
    public static async Task<List<Visit>> VisitsAsync(AppDbContext db, DateTime sinceUtc, string? email = null, bool trails = false, bool testing = false)
    {
        var all = await VisitsAllAsync(db, sinceUtc, email, trails);
        return testing ? all : all.Where(v => !IsTesting(v.Source)).ToList();
    }

    public static bool IsTesting(string? source) => source is not null && source.StartsWith("testing:", StringComparison.Ordinal);

    static async Task<List<Visit>> VisitsAllAsync(AppDbContext db, DateTime sinceUtc, string? email, bool trails)
    {
        await EnsureAsync(db);
        var cols = "Id, Email, UserId, StartUtc, LastUtc, Pages, Actions, Device, ActiveSec, Source, " + (trails ? "Trail" : "CAST(NULL AS nvarchar(1)) AS Trail");
        if (!db.Database.IsSqlServer()) cols = cols.Replace("CAST(NULL AS nvarchar(1))", "NULL");
        return email is null
            ? await db.Database.SqlQueryRaw<Visit>($"SELECT {cols} FROM PartnerVisits WHERE LastUtc >= {{0}}", sinceUtc).ToListAsync()
            : await db.Database.SqlQueryRaw<Visit>($"SELECT {cols} FROM PartnerVisits WHERE Email = {{0}} AND LastUtc >= {{1}}", Key(email), sinceUtc).ToListAsync();
    }

    // ---------------------------------------------------------------- time on site and the "very interested" flag
    /// <summary>Lifetime time on site that makes someone "very interested" (owner 2026-10-23: "they spend 30 min on the site");
    /// <c>PartnerFlow:InterestedMinutes</c> in appsettings.json.</summary>
    public static TimeSpan Threshold(IConfiguration cfg) => TimeSpan.FromMinutes(Math.Max(1, cfg.GetValue("PartnerFlow:InterestedMinutes", 30)));

    /// <summary>Today's midnight, Eastern, in UTC.</summary>
    public static DateTime TodayStartUtc()
    {
        var now = DateTime.UtcNow; var east = SiteTime.ToEastern(now);
        return now - (east - east.Date);
    }

    /// <summary>Time on site between two moments: each visit's part inside them.</summary>
    /// (A visit across the edge counts its active time in proportion to the part inside.)
    public static TimeSpan Between(IEnumerable<Visit> visits, DateTime fromUtc, DateTime toUtc) => TimeSpan.FromSeconds(visits.Select(v =>
    {
        var wall = (v.LastUtc - v.StartUtc).TotalSeconds;
        var inside = ((v.LastUtc < toUtc ? v.LastUtc : toUtc) - (v.StartUtc > fromUtc ? v.StartUtc : fromUtc)).TotalSeconds;
        return inside <= 0 && wall > 0 ? 0 : wall <= 0 ? (v.StartUtc >= fromUtc && v.StartUtc < toUtc ? v.Length.TotalSeconds : 0) : v.Length.TotalSeconds * Math.Min(1, inside / wall);
    }).Sum());
    public static TimeSpan Today(IEnumerable<Visit> visits) => Between(visits, TodayStartUtc(), DateTime.MaxValue);
    public static TimeSpan Lifetime(IEnumerable<Visit> visits) => TimeSpan.FromSeconds(visits.Sum(v => v.Length.TotalSeconds));

    /// <summary>When the lifetime time on site reached <paramref name="threshold"/> ("very interested" since), or null: not yet.</summary>
    public static DateTime? CrossedAt(IEnumerable<Visit> visits, TimeSpan threshold)
    {
        var sum = TimeSpan.Zero;
        foreach (var v in visits.OrderBy(v => v.StartUtc))
        {
            if (sum + v.Length >= threshold) return v.StartUtc + (threshold - sum);
            sum += v.Length;
        }
        return null;
    }

    /// <summary>How many people and anonymous visitors are "very interested" and were on the site since <paramref name="activeSinceUtc"/>
    /// (the Admin Home tile). One small grouped query, not every visit.</summary>
    public static async Task<int> InterestedCountAsync(AppDbContext db, TimeSpan threshold, DateTime activeSinceUtc)
    {
        try
        {
            await EnsureAsync(db);
            if (db.Database.IsSqlServer())
                return (await db.Database.SqlQuery<int>($"""
                    SELECT COUNT(*) AS Value FROM (SELECT CASE WHEN Email <> '' THEN Email ELSE UserId END AS K FROM PartnerVisits
                    WHERE Source IS NULL OR Source NOT LIKE 'testing:%'
                    GROUP BY CASE WHEN Email <> '' THEN Email ELSE UserId END
                    HAVING SUM(CAST(COALESCE(ActiveSec, DATEDIFF(second, StartUtc, LastUtc)) AS bigint)) >= {(long)threshold.TotalSeconds} AND MAX(LastUtc) >= {activeSinceUtc}) x
                    """).ToListAsync())[0];
            return (await VisitsAsync(db, DateTime.MinValue)).GroupBy(v => v.Email.Length > 0 ? v.Email : v.UserId)
                .Count(g => Lifetime(g) >= threshold && g.Max(v => v.LastUtc) >= activeSinceUtc);
        }
        catch (Exception) { return 0; }   // a badge never breaks the admin pages
    }

    /// <summary>What someone looked at most (owner 2026-10-23, suggestion 4): from their visits' trails, the busiest lines, things picked
    /// on the map, files, layers and views – each with how many times. Groups with nothing are left out.</summary>
    public static List<(string Group, List<(string Item, int N)> Top)> Profile(IEnumerable<Visit> visits, int top = 5)
    {
        var steps = visits.SelectMany(v => v.Steps).ToList();
        List<(string, int)> Of(params string[] prefixes) => steps.Select(s => prefixes.FirstOrDefault(p => s.StartsWith(p)) is { } p ? s[p.Length..] : null)
            .Where(s => s is { Length: > 0 } && s != "…" && !s.EndsWith(" min on the page")).GroupBy(s => s!).OrderByDescending(g => g.Count()).Take(top).Select(g => (g.Key, g.Count())).ToList();
        return new (string, List<(string, int)>)[]
        {
            ("Picked on the map", Of("a:pick: ")), ("Lines (1D)", Of("a:line: ")), ("Files opened", Of("a:file: ", "a:opened ")),
            ("Layers switched on", Of("a:on: ")), ("Views", Of("a:view: ")), ("Properties", Of("a:project: ")), ("Offer page", Of("a:offer: ")),
            ("Searched for", Of("a:search: ", "a:search (no result): ")), ("Tours", Of("a:tour ")), ("Videos", Of("a:video: ")),
            ("Read down the page", Of("a:read: ")), ("Time in the viewer", TimeSpent(visits).Take(top).Select(x => (x.What, x.Min)).ToList()),
            ("Problems they hit", Of("a:error: ")),
        }.Where(g => g.Item2.Count > 0).ToList();
    }

    /// <summary>The "time: 3D view 4 min" steps added up per view or panel (Admin › Partners), most minutes first.</summary>
    public static List<(string What, int Min)> TimeSpent(IEnumerable<Visit> visits) => visits.SelectMany(v => v.Steps)
        .Select(s => System.Text.RegularExpressions.Regex.Match(s, @"^a:time: (.+) (\d+) min$")).Where(m => m.Success)
        .GroupBy(m => m.Groups[1].Value).Select(g => (g.Key, g.Sum(m => int.Parse(m.Groups[2].Value)))).OrderByDescending(x => x.Item2).ToList();

    /// <summary>Everyone's searches, problems, tours, videos and reading of the last 30 days for Admin › Partners' "More signals".</summary>
    public static List<(string Group, List<(string Item, int N)> Top)> Signals(IEnumerable<Visit> visits, int top = 10)
    {
        var steps = visits.SelectMany(v => v.Steps.Distinct()).ToList();   // (per visit: one person searching the same word twice counts once)
        List<(string, int)> Of(params string[] prefixes) => steps.Select(s => prefixes.FirstOrDefault(p => s.StartsWith(p)) is { } p ? s[p.Length..] : null)
            .Where(s => s is { Length: > 0 }).GroupBy(s => s!).OrderByDescending(g => g.Count()).Take(top).Select(g => (g.Key, g.Count())).ToList();
        return new (string, List<(string, int)>)[]
        {
            ("Searched for, found nothing", Of("a:search (no result): ")), ("Searched for", Of("a:search: ")),
            ("Problems visitors hit", Of("a:error: ")), ("Tours: how far", Of("a:tour ")), ("Videos watched", Of("a:video: ")),
            ("Read down the page", Of("a:read: ")), ("Minutes in each view and panel", TimeSpent(visits).Take(top).Select(x => (x.What, x.Min)).ToList()),
        }.Where(g => g.Item2.Count > 0).ToList();
    }

    /// <summary>A visit's source in plain words: "Google", "LinkedIn", "Email (welcome)", "example.ca"; null = direct.</summary>
    public static string SourceName(string? s) => s switch
    {
        null or "" => "direct",
        _ when s.StartsWith("testing:") => $"Testing ({s[8..]})",
        _ when s.StartsWith("email-") => $"Email ({s[6..]})",
        _ => s,
    };

    /// <summary>Where this request's visit came from: a tracked email's button (cookie kg_src, set by /t/c), a utm_source tag, or the
    /// referring site's name (our own site and none = null, "direct").</summary>
    static string? SourceOf(HttpContext http, string? referrerHost, string? utm)
    {
        if (http.Request.Cookies["kg_src"] is { Length: > 0 and <= 40 } c && c.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_')) return c;
        if (Clean(utm, 40) is { } u && u.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_' or '.')) return u.ToLowerInvariant();
        var h = (referrerHost ?? "").Trim().ToLowerInvariant();
        if (h.Length == 0 || h.Length > 100 || h == http.Request.Host.Host.ToLowerInvariant() || h.EndsWith("orebrain.ca") || h.EndsWith("orebrain.ca")) return null;
        if (h.StartsWith("www.")) h = h[4..];
        bool Has(params string[] x) => x.Any(n => h == n || h.EndsWith("." + n) || h.StartsWith(n + "."));
        return Has("google") || h.Contains(".google.") ? (h.StartsWith("mail.") ? "Email (Gmail)" : "Google")
            : Has("bing.com") ? "Bing" : Has("duckduckgo.com") ? "DuckDuckGo" : Has("linkedin.com", "lnkd.in") ? "LinkedIn"
            : Has("facebook.com", "fb.com", "m.facebook.com", "l.facebook.com") ? "Facebook" : Has("x.com", "t.co", "twitter.com") ? "X (Twitter)"
            : Has("outlook.live.com", "outlook.office.com", "outlook.office365.com") ? "Email (Outlook)" : h;
    }

    /// <summary>One anonymous visitor (no login, or not linked to one yet), for Admin › Partners.</summary>
    public record Visitor(string Id, List<Visit> Visits, TimeSpan Today, TimeSpan OnSite, DateTime LastSeen, int Pages, DateTime? InterestedSince, List<string> Top)
    {
        public bool Interested => InterestedSince is not null;
        /// <summary>"Visitor 3F2A9C" – the cookie id's first six characters; nothing else is known about them.</summary>
        public string Name => "Visitor " + Id[2..Math.Min(Id.Length, 8)].ToUpperInvariant();
    }

    /// <summary>Anonymous visitors not linked to an email: the very interested first, then by last seen.</summary>
    public static List<Visitor> Visitors(IEnumerable<Visit> visits, TimeSpan threshold) => visits.Where(v => v.Anonymous && v.Email.Length == 0)
        .GroupBy(v => v.UserId).Select(g =>
        {
            var vs = g.OrderByDescending(v => v.StartUtc).ToList();
            var top = vs.SelectMany(v => v.Steps).Where(x => x.StartsWith("a:") && x != "a:…").GroupBy(x => x[2..])
                .OrderByDescending(x => x.Count()).Take(2).Select(x => x.Key).ToList();
            return new Visitor(g.Key, vs, Today(vs), Lifetime(vs), vs.Max(v => v.LastUtc), vs.Sum(v => v.Pages), CrossedAt(vs, threshold), top);
        })
        .OrderByDescending(x => x.Interested).ThenByDescending(x => x.LastSeen).ToList();

    // ---------------------------------------------------------------- email opens and clicks
    static IDataProtector? protector;
    /// <summary>Called once at start-up (Program.cs).</summary>
    public static void UseProtector(IDataProtectionProvider p) => protector = p.CreateProtector("PartnerTracking.Mail");

    record Mark(string E, string K, string? U);

    static string? Token(string email, string what, string? url)
    {
        if (protector is null) return null;
        var bytes = protector.Protect(JsonSerializer.SerializeToUtf8Bytes(new Mark(Key(email), what, url)));
        return Convert.ToBase64String(bytes).Replace('+', '-').Replace('/', '_').TrimEnd('=');
    }

    static Mark? Read(string token)
    {
        if (protector is null || token.Length > 3000) return null;
        try
        {
            var b64 = token.Replace('-', '+').Replace('_', '/');
            b64 += new string('=', (4 - b64.Length % 4) % 4);
            return JsonSerializer.Deserialize<Mark>(protector.Unprotect(Convert.FromBase64String(b64)));
        }
        catch (Exception) { return null; }
    }

    /// <summary>Open and click tracking for one email to a partner or applicant (<paramref name="what"/>: "agreement", "welcome",
    /// "reminder", "nudge"). Null before start-up has set the key – the email then goes out untracked.</summary>
    public static EmailTrack? For(string site, string email, string what) =>
        Token(email, what, null) is not { } open ? null
            : new EmailTrack($"{site.TrimEnd('/')}/t/o?t={open}", url => Token(email, what, url) is { } t ? $"{site.TrimEnd('/')}/t/c?t={t}" : url);
    // the token goes in the query string (2026-10-29): a click token carries the whole set-password link, longer than the 260
    // characters IIS (http.sys) allows in one path segment, which answered "400 Invalid URL". /t/x/{token} still works for old emails.

    static readonly byte[] Gif = Convert.FromBase64String("R0lGODlhAQABAIAAAAAAAP///yH5BAEAAAAALAAAAAABAAEAAAIBRAA7");
    static readonly ConcurrentDictionary<string, DateTime> recentOpens = new();

    /// <summary>The endpoints: /t/o/{token} (the 1×1 picture), /t/c/{token} (a button click, then on to the real page) and
    /// POST /api/track (kg-track.js: an action or a heartbeat from a signed-in partner's page).</summary>
    public static void Map(WebApplication app)
    {
        app.MapGet("/t/o/{token?}", async (string? token, string? t, AppDbContext db, HttpContext http) =>
        {
            token ??= t ?? "";
            if (Read(token) is { } m)
            {
                // mail apps fetch a picture more than once: one "opened" per email per hour is plenty
                var k = m.E + "|" + m.K;
                if (!recentOpens.TryGetValue(k, out var last) || DateTime.UtcNow - last > TimeSpan.FromHours(1))
                {
                    recentOpens[k] = DateTime.UtcNow;
                    await RecordAsync(db, m.E, "email_open", m.K);
                }
            }
            http.Response.Headers.CacheControl = "no-store";
            return Results.File(Gif, "image/gif");
        });
        app.MapGet("/t/c/{token?}", async (string? token, string? t, AppDbContext db, HttpContext http) =>
        {
            token ??= t ?? "";
            // the target is inside the protected token, so this can't be used to send people anywhere else
            if (Read(token) is not { U: { } url } m || !Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme is not ("https" or "http"))
                return Results.Redirect("/");
            await RecordAsync(db, m.E, "email_click", m.K);
            // the visit this click starts came from this email (Admin › Partners "came from"); 10 minutes is plenty to arrive
            http.Response.Cookies.Append("kg_src", "email-" + new string(m.K.Where(char.IsAsciiLetterOrDigit).Take(20).ToArray()),
                new CookieOptions { MaxAge = TimeSpan.FromMinutes(10), HttpOnly = true, SameSite = SameSiteMode.Lax, Secure = http.Request.IsHttps });
            // this browser is the person we emailed (owner 2026-10-23, Admin › Mailing): its earlier and later visits join their email.
            // A browser without the visitor cookie gets one here – the same id and lifetime kg-track.js uses (readable by it, not HttpOnly)
            var vid = VisitorId(http);
            if (vid is null)
            {
                vid = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
                http.Response.Cookies.Append("kg_v", vid, new CookieOptions
                    { MaxAge = TimeSpan.FromSeconds(34560000), Path = "/", HttpOnly = false, SameSite = SameSiteMode.Lax, Secure = http.Request.IsHttps });
            }
            await LinkAsync(http, db, m.E, vid);
            return Results.Redirect(u.Host == http.Request.Host.Host ? u.PathAndQuery + u.Fragment : u.ToString());
        });
        app.MapPost("/api/track", async (HttpContext http, AppDbContext db) =>
        {
            if (Who(http) is not { } who) return Results.NoContent();
            string? a = null, page = null, refHost = null, utm = null, here = null, screen = null;
            try
            {
                using var doc = await JsonDocument.ParseAsync(http.Request.Body);
                if (doc.RootElement.TryGetProperty("a", out var p) && p.ValueKind == JsonValueKind.String) a = Clean(p.GetString(), 70);
                // the page's own address when it happened (/map keeps its view, line and layers in it): Admin › Activity's chip opens it
                if (doc.RootElement.TryGetProperty("h", out var h) && h.ValueKind == JsonValueKind.String) here = LocalHref(h.GetString());
                // the page the browser is showing (every page since 2026-11-29: the server's own log misses back-button and cached
                // pages; Add merges it with the server's entry for the same page), with its query so the chip opens the same page
                if (doc.RootElement.TryGetProperty("p", out var pg) && pg.ValueKind == JsonValueKind.String && pg.GetString() is { Length: > 0 and < 200 } path)
                    page = WithHref("p:" + PageName(path.Split('?', '#')[0]), LocalHref(path));
                // where the page came from (the beacon's own Referer is our page): the referring site's host and a utm_source tag
                if (doc.RootElement.TryGetProperty("r", out var r) && r.ValueKind == JsonValueKind.String) refHost = r.GetString();
                if (doc.RootElement.TryGetProperty("u", out var us) && us.ValueKind == JsonValueKind.String) utm = us.GetString();
                // the browser window's size, "1536x864" (2026-12-07): the investor summary takes its pictures at the size they saw
                if (doc.RootElement.TryGetProperty("s", out var sz) && sz.ValueKind == JsonValueKind.String
                    && System.Text.RegularExpressions.Regex.IsMatch(sz.GetString() ?? "", @"^\d{3,4}x\d{3,4}$")) screen = sz.GetString();
            }
            catch (Exception) { return Results.NoContent(); }
            // (from one of our own connections: the visit is ours, testing – OwnerIps)
            var src = await OwnerIps.WhoAsync(http) is { } mine ? "testing:" + mine : SourceOf(http, refHost, utm);
            if (page is not null) await StepAsync(http, db, who, page, src, screen);
            if (a is not null || page is null) await StepAsync(http, db, who, a is null ? null : WithHref("a:" + a, here), src, page is null ? screen : null,
                a is null ? here : null);
            return Results.NoContent();
        }).DisableAntiforgery();
    }

    // ---------------------------------------------------------------- visits
    /// <summary>A signed-in partner (UserId, email), a public visitor with the kg_v cookie ("v:id", "" – the email is looked up
    /// in <see cref="StepAsync"/> once linked), or null: owners (and DevOwner / local mode, which sign in as the owner) never.</summary>
    static (string UserId, string Email)? Who(HttpContext http)
    {
        var u = http.User;
        if (u.IsInRole(Seeder.AdminRole)) return null;
        if (u.Identity?.IsAuthenticated == true && u.IsInRole(Seeder.DataRoomRole))
        {
            if (u.FindFirstValue(ClaimTypes.NameIdentifier) is not { } id) return null;
            var email = u.FindFirstValue(ClaimTypes.Email) ?? u.Identity.Name;
            return string.IsNullOrWhiteSpace(email) ? null : (id, Key(email));
        }
        return VisitorId(http) is { } v ? ("v:" + v, "") : null;
    }

    /// <summary>The anonymous visitor cookie kg-track.js sets (12–32 letters and digits), or null.</summary>
    static string? VisitorId(HttpContext http) =>
        http.Request.Cookies["kg_v"] is { Length: >= 12 and <= 32 } c && c.All(char.IsAsciiLetterOrDigit) ? c.ToLowerInvariant() : null;

    static readonly ConcurrentDictionary<string, byte> linked = new();

    /// <summary>"Linked" (owner 2026-10-23): this browser's anonymous visits now belong to <paramref name="email"/> – called when
    /// it applies for partner access, when a partner signs in from it, and when a tracked email's button is clicked in it (/t/c, with
    /// <paramref name="visitorId"/> when that click just set the cookie). Later signed-out visits from it carry the email too.</summary>
    public static async Task LinkAsync(HttpContext http, AppDbContext db, string? email, string? visitorId = null)
    {
        if ((visitorId ?? VisitorId(http)) is not { } v || string.IsNullOrWhiteSpace(email)) return;
        var e = Key(email);
        if (!linked.TryAdd(v + "|" + e, 0)) return;
        try
        {
            await EnsureAsync(db);
            var n = await db.Database.ExecuteSqlAsync($"UPDATE PartnerVisits SET Email = {e} WHERE UserId = {"v:" + v} AND Email <> {e}");
            live.GetOrAdd("v:" + v, _ => new Live()).Email = e;   // (a fresh cookie has no rows yet: its first visit is saved with the email)
            if (n > 0) await RecordAsync(db, e, "visitor_linked", $"{n} earlier visit{(n == 1 ? "" : "s")} without a login");
        }
        catch (Exception) { linked.TryRemove(v + "|" + e, out _); }
    }

    sealed class Live
    {
        public long Id;
        public DateTime Start, Last, Saved;
        public int Pages, Actions, Active;   // Active: seconds of real activity
        public string? Email;   // an anonymous visitor's linked email: null = not looked up yet, "" = none
        public string? Device;  // as saved, with " · 1536x864" once the page has said its window size
        public List<string> Trail = [];
        public readonly SemaphoreSlim Lock = new(1, 1);
    }
    static readonly ConcurrentDictionary<string, Live> live = new();

    static readonly HashSet<string> DocExt = [".pdf", ".doc", ".docx", ".xls", ".xlsx", ".csv", ".txt", ".zip", ".dxf", ".dwg", ".kmz", ".kml", ".pptx"];

    /// <summary>Middleware (after authentication): a partner's page view or document open becomes a step of their visit.</summary>
    public static async Task Middleware(HttpContext http, RequestDelegate next)
    {
        await next(http);
        // (206: the PDF viewer reads a PDF in parts – each part is the same file, merged in Add)
        if (!HttpMethods.IsGet(http.Request.Method) || http.Response.StatusCode is not (200 or 206 or 404) || Who(http) is not { } who) return;
        var path = http.Request.Path.Value ?? "/";
        string? step = null;
        // a page or file that isn't there (owner 2026-11-01 "Build 1–7": a stuck visitor shouldn't look like a bored one) – only what
        // the browser opened itself, not a script's lookup or a missing picture
        if (http.Response.StatusCode == 404)
        {
            // (/not-found: Program.cs runs the branded page again for the same request – the missing path is already logged)
            if (http.Request.Headers["Sec-Fetch-Dest"].ToString() is "" or "document" or "iframe" && !path.StartsWith("/api/")
                && !path.Equals("/not-found", StringComparison.OrdinalIgnoreCase)) step = "a:error: 404 " + Clean(path, 50);
        }
        else if (path.StartsWith("/files/", StringComparison.OrdinalIgnoreCase) || path.StartsWith("/preview/files/", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/public/", StringComparison.OrdinalIgnoreCase))
        {
            // every file lookup (owner 2026-10-23), the library's included (/files/library/…); not pictures drawn inside a page
            var name = Uri.UnescapeDataString(path[(path.LastIndexOf('/') + 1)..]);
            var opened = http.Request.Headers["Sec-Fetch-Dest"].ToString() is "document" or "iframe" || DocExt.Contains(Path.GetExtension(name).ToLowerInvariant());
            if (opened && !http.Request.Query.ContainsKey("thumb")) step = WithHref("a:file: " + Clean(name, 60), LocalHref(http.Request.Path.ToUriComponent()));
        }
        else if (http.Response.StatusCode != 200) return;
        // pages: only what the browser opens as a page – not the views /map loads in its frames (the page sends "view: …" for
        // those) nor a script's fetch sent on to the sign-in page
        else if (http.Response.ContentType?.StartsWith("text/html") == true && !path.StartsWith("/api/") && !path.StartsWith("/t/")
                 && http.Request.Headers["Sec-Fetch-Dest"].ToString() is "" or "document")
            step = WithHref("p:" + PageName(path), LocalHref(http.Request.Path.ToUriComponent() + http.Request.QueryString.ToUriComponent()));
        if (step is null) return;
        if (!who.UserId.StartsWith("v:") && VisitorId(http) is not null)   // a partner signed in from a browser seen before: link it
            await LinkAsync(http, http.RequestServices.GetRequiredService<AppDbContext>(), who.Email);
        var referrer = Uri.TryCreate(http.Request.Headers.Referer.ToString(), UriKind.Absolute, out var rf) ? rf.Host : null;
        try { await StepAsync(http, http.RequestServices.GetRequiredService<AppDbContext>(), who, step, SourceOf(http, referrer, http.Request.Query["utm_source"])); }
        catch (Exception e) { http.RequestServices.GetRequiredService<ILogger<Visit>>().LogWarning(e, "Partner visit not recorded"); }
    }

    /// <summary>Adds one step (or, with null, just a heartbeat) to the partner's current visit, starting a new one after 30 quiet
    /// minutes. One row per visit: a new visit is an INSERT, every later step an UPDATE of that row.</summary>
    static readonly TimeSpan IdleCap = TimeSpan.FromMinutes(5);   // a step after a quiet spell adds at most this much active time

    static DateTime lastSweep;
    // new anonymous visits per client IP (window start, count): more than NewVisitCap in NewVisitWindow are not recorded
    static readonly ConcurrentDictionary<string, (DateTime Start, int N)> newVisits = new();
    static readonly TimeSpan NewVisitWindow = TimeSpan.FromMinutes(10);
    const int NewVisitCap = 30;

    /// <summary>Bounds the memory: idle visits leave <see cref="live"/> (a warm one is reloaded from PartnerVisits on its next
    /// step), old per-IP counters go, and the <see cref="linked"/> dedupe cache is cleared when large (LinkAsync is an idempotent UPDATE).</summary>
    static void Sweep(DateTime now)
    {
        if (linked.Count > 20000) linked.Clear();
        if (live.Count <= 500 || now - lastSweep < TimeSpan.FromMinutes(1)) return;
        lastSweep = now;
        var cutoff = now - VisitGap;
        foreach (var (k, v) in live)
            // not while a step holds it; keep a fresh cookie's link (no row yet) until its first visit is saved
            if (v.Last < cutoff && v.Lock.CurrentCount == 1 && !(v.Id == 0 && !string.IsNullOrEmpty(v.Email)))
                live.TryRemove(new KeyValuePair<string, Live>(k, v));
        foreach (var (ip, c) in newVisits)
            if (c.Start < now - NewVisitWindow) newVisits.TryRemove(new KeyValuePair<string, (DateTime, int)>(ip, c));
    }

    /// <summary>False when this client IP has started more than <see cref="NewVisitCap"/> new anonymous visits in the window.</summary>
    static bool NewVisitAllowed(HttpContext http, DateTime now)
    {
        var c = newVisits.AddOrUpdate(SignInSecurity.ClientIp(http), _ => (now, 1),
            (_, o) => now - o.Start > NewVisitWindow ? (now, 1) : (o.Start, o.N + 1));
        return c.N <= NewVisitCap;
    }

    static async Task StepAsync(HttpContext http, AppDbContext db, (string UserId, string Email) who, string? step, string? source = null, string? screen = null, string? moved = null)
    {
        await EnsureAsync(db);
        Sweep(DateTime.UtcNow);
        var v = live.GetOrAdd(who.UserId, _ => new Live());
        await v.Lock.WaitAsync();
        try
        {
            var now = DateTime.UtcNow;
            if (v.Id == 0)
            {
                // after a restart: carry on with the partner's last visit if it's still warm
                var last = (await db.Database.SqlQueryRaw<Visit>(
                    "SELECT Id, Email, UserId, StartUtc, LastUtc, Pages, Actions, Device, ActiveSec, Source, Trail FROM PartnerVisits WHERE UserId = {0} AND LastUtc >= {1}",
                    who.UserId, now - VisitGap).ToListAsync()).OrderByDescending(x => x.LastUtc).FirstOrDefault();
                if (last is not null)
                {
                    v.Id = last.Id; v.Start = last.StartUtc; v.Last = last.LastUtc; v.Pages = last.Pages; v.Actions = last.Actions; v.Trail = last.RawSteps;
                    v.Device = last.Device; v.Active = (int)last.Length.TotalSeconds;
                }
            }
            var email = who.Email;
            if (email.Length == 0)   // an anonymous visitor: the email their browser was linked to, if any
                email = v.Email ??= (await db.Database.SqlQuery<string>(
                    $"SELECT Email AS Value FROM PartnerVisits WHERE UserId = {who.UserId} AND Email <> ''").ToListAsync()).FirstOrDefault() ?? "";
            if (v.Id == 0 || now - v.Last > VisitGap)
            {
                if (step is null) return;   // a heartbeat alone doesn't start a visit
                if (v.Id == 0 && who.UserId.StartsWith("v:") && !NewVisitAllowed(http, now)) return;   // made-up cookies from one IP
                v.Start = now; v.Last = now; v.Pages = 0; v.Actions = 0; v.Active = 0; v.Trail = [];
                Add(v, step, now);
                var device = Device(http.Request.Headers.UserAgent.ToString());
                if (screen is not null) device += " · " + screen;
                v.Device = device;
                var trail = JsonSerializer.Serialize(v.Trail);
                v.Id = db.Database.IsSqlServer()
                    ? (await db.Database.SqlQuery<long>($"""
                        INSERT INTO PartnerVisits (Email, UserId, StartUtc, LastUtc, Pages, Actions, Device, Trail, ActiveSec, Source) OUTPUT INSERTED.Id AS Value
                        VALUES ({email}, {who.UserId}, {now}, {now}, {v.Pages}, {v.Actions}, {device}, {trail}, {0}, {source})
                        """).ToListAsync())[0]
                    : (await db.Database.SqlQuery<long>($"""
                        INSERT INTO PartnerVisits (Email, UserId, StartUtc, LastUtc, Pages, Actions, Device, Trail, ActiveSec, Source)
                        VALUES ({email}, {who.UserId}, {now}, {now}, {v.Pages}, {v.Actions}, {device}, {trail}, {0}, {source}) RETURNING Id AS Value
                        """).ToListAsync())[0];
                v.Saved = now;
                return;
            }
            v.Active += (int)Math.Min((now - v.Last).TotalSeconds, IdleCap.TotalSeconds);
            v.Last = now;
            if (step is not null) Add(v, step, now);
            // a heartbeat with a new address: the last step's screen moved on (the map panned, the 3D camera turned) – its address now says
            // where it ended up; its text and time stay
            else if (moved is not null && v.Trail.Count > 0 && StepHref(v.Trail[^1]) is { } lh && lh != moved
                     && lh.Split('?', '#')[0].Equals(moved.Split('?', '#')[0], StringComparison.OrdinalIgnoreCase))
            {
                var t = v.Trail[^1];
                v.Trail[^1] = StepSec(t) is { } t0 ? Timed(WithHref(StepText(t), moved), t0) : WithHref(StepText(t), moved);
                v.Saved = DateTime.MinValue;   // (written now, not at the next minute)
            }
            // the window size, once a visit (its first page usually reaches the server before the page's script says it)
            if (screen is not null && v.Device is { } dv && !dv.Contains(" · "))
            {
                v.Device = dv + " · " + screen;
                await db.Database.ExecuteSqlAsync($"UPDATE PartnerVisits SET Device = {v.Device} WHERE Id = {v.Id}");
            }
            if (step is null && now - v.Saved < TimeSpan.FromMinutes(1)) return;   // heartbeats: at most one write a minute
            await db.Database.ExecuteSqlAsync($"""
                UPDATE PartnerVisits SET LastUtc = {now}, Pages = {v.Pages}, Actions = {v.Actions}, ActiveSec = {v.Active}, Trail = {JsonSerializer.Serialize(v.Trail)} WHERE Id = {v.Id}
                """);
            v.Saved = now;
        }
        finally { v.Lock.Release(); }
    }

    static void Add(Live v, string step, DateTime now)
    {
        step = Timed(step, (int)(now - v.Start).TotalSeconds);
        // the same file again (the PDF viewer's parts, its frame and the click that opened it): one file lookup
        var t = StepText(step);
        if (t.StartsWith("a:file: ") && v.Trail.TakeLast(4).Select(StepText).Any(x => x.StartsWith("a:file: ") && (x == t || x.StartsWith(t.TrimEnd('…')) || t.StartsWith(x.TrimEnd('…'))))) return;
        var again = v.Trail.Count > 0 && StepText(v.Trail[^1]) == t;
        // (a page: the server logs it and the page itself says so too – kg-track.js, 2026-11-29 – one page, counted once)
        if (t.StartsWith("p:")) { if (!again) v.Pages++; } else v.Actions++;
        // (it keeps the time it first happened: the screen's time runs from then)
        if (again) { if (StepHref(step) is { Length: > 0 }) v.Trail[^1] = StepSec(v.Trail[^1]) is { } t0 ? Timed(step, t0) : step; return; }   // the same step again: counted, not repeated (its latest address kept)
        if (v.Trail.Count < TrailMax) v.Trail.Add(step);
        else if (v.Trail[^1] != "a:…") v.Trail[^1] = "a:…";
    }

    static string? Clean(string? s, int max)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = System.Text.RegularExpressions.Regex.Replace(s, @"\s+", " ").Trim();
        return s.Length > max ? s[..max] + "…" : s;
    }

    /// <summary>A page's plain name for the trail and the flow chart.</summary>
    public static string PageName(string path)
    {
        var p = path.TrimEnd('/').ToLowerInvariant();
        return p switch
        {
            "" or "/index" => "Home page",
            "/map" => "Ore Brain map",
            "/map/line" => "1D line sections",
            "/dataroom" => "Data room",
            "/dataroom/offer" => "Offer",
            "/dataroom/requests" => "My requests",
            "/dataroom/present" => "Presentation",
            "/explore" => "Explore",
            "/tours" => "Tours",
            "/library" => "Library",
            "/documents" => "Documents",
            "/account/login" => "Sign-in",
            _ when p.StartsWith("/tours/") => "Tour",
            _ when p.StartsWith("/library") => "Library",
            _ when p.StartsWith("/documents") => "Documents",
            _ when p.StartsWith("/showings") => "Showings",
            _ => System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(p.Trim('/').Split('/')[0].Replace('-', ' ')),
        };
    }

    /// <summary>"Chrome on Windows", "Safari on iPhone" – enough to tell office from phone.</summary>
    public static string Device(string ua)
    {
        var os = ua.Contains("iPhone") ? "iPhone" : ua.Contains("iPad") ? "iPad" : ua.Contains("Android") ? "Android"
            : ua.Contains("Windows") ? "Windows" : ua.Contains("Mac OS") ? "Mac" : ua.Contains("Linux") ? "Linux" : "other";
        var br = ua.Contains("Edg/") ? "Edge" : ua.Contains("Firefox/") ? "Firefox" : ua.Contains("Chrome/") || ua.Contains("CriOS/") ? "Chrome"
            : ua.Contains("Safari/") ? "Safari" : "browser";
        return $"{br} on {os}";
    }

    /// <summary>Once a day: trails older than 12 months are cleared; the visit's totals stay.</summary>
    public static async Task TrimAsync(AppDbContext db)
    {
        await EnsureAsync(db);
        await db.Database.ExecuteSqlAsync($"UPDATE PartnerVisits SET Trail = NULL WHERE LastUtc < {DateTime.UtcNow.AddMonths(-12)} AND Trail IS NOT NULL");
    }
}
