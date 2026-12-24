using Dapper;
using Microsoft.AspNetCore.Identity;
using NCS.Apps.Common;
using OreBrain.Data;

namespace OreBrain.Services;

/// <summary>
/// ORE BRAIN AS A WEB MANAGEMENT CONNECTED APP (2026-12-24, Graham: "all the pages in the CMS and then the app can have the 3d viewer").
/// The orebrain.ca pages (home, about, contact, terms...) live in Web Management (our CMS); this app keeps the map, the 3D viewer and
/// everything behind them. It talks to WM only through NCS.Apps.Common (Web Management\Apps\NEW-APP-CHECKLIST.md), and only when
/// <c>Bridge:AppKey</c> is set, so without that section the site runs exactly as before.
/// <list type="bullet">
/// <item><b>Sign-in from the CMS</b>: WM's button posts a signed one-time pass to <c>/Admin/Bridge</c>. It signs in the Ore Brain login with
///   the same email; it never makes a login, and roles and set grants stay Ore Brain's. Admin logins come in this way only while
///   <c>Bridge:AdminsMayUse</c> is true (they skip Ore Brain's own two-step, so WM's sign-in must be as strong).</item>
/// <item><b>The CMS site's look</b>: <c>SiteTemplate</c> (WM's header, menu and footer) around the ordinary pages (_Layout), never round the
///   full-screen map / 3D pages, Admin or /embed.</item>
/// <item><b>Pages moved to the CMS</b>: with <c>Cms:SiteUrl</c> set, "/terms" and "/contact" send visitors to the same address on the CMS
///   site, and this app's own "/" opens the map (sign-in first): the CMS's App block sends visitors to the app's front door, and the CMS
///   site's own home is the public front page. Client-site hosts keep their profile page on "/" (ClientSites.Middleware runs first).</item>
/// <item><b>Embed</b>: pages under <c>/embed</c> (today /embed/demo, the public demo) may be framed by <c>Embed:FrameAncestors</c>; every
///   other page stays unframeable. Layout <c>_EmbedLayout</c> posts its height to the parent ({type:"ncs-app", v:1, height}).</item>
/// <item><c>/connected/ping</c> (WM's "Test connection"), <c>/connected/summary</c> (the WM dashboard card, counts only), <c>/health</c>.</item>
/// </list>
/// </summary>
public static class CmsConnect
{
    public static bool On(IConfiguration cfg) => !string.IsNullOrWhiteSpace(cfg["Bridge:AppKey"]);

    /// <summary>The CMS site's address (no trailing slash), or null when the public pages still live here.</summary>
    public static string? SiteUrl(IConfiguration cfg) => cfg["Cms:SiteUrl"] is { Length: > 0 } u ? u.TrimEnd('/') : null;

    public static void Add(WebApplicationBuilder builder)
    {
        var cfg = builder.Configuration;
        // NCS.Apps.Common's SqlDb reads ConnectionStrings:Default; Ore Brain's is SqlServer. Same database.
        if (string.IsNullOrEmpty(cfg.GetConnectionString("Default")) && cfg.GetConnectionString("SqlServer") is { Length: > 0 } cs)
            cfg["ConnectionStrings:Default"] = cs;
        builder.Services.AddSingleton<SqlDb>();
        if (!On(cfg)) return;
        builder.Services.AddSingleton<Bridge>();
        builder.Services.AddHttpClient(SiteTemplate.HttpClientName, h => h.Timeout = TimeSpan.FromSeconds(4));
        builder.Services.AddSingleton<SiteTemplate>();
        builder.Services.AddHttpClient(WmSite.HttpClientName, h => h.Timeout = TimeSpan.FromSeconds(4));
        builder.Services.AddSingleton<WmSite>();
    }

    /// <summary>The two tables the pass check needs (NCS.Apps.Common sql/required-tables.sql), made on first start like the other
    /// runtime tables. bridge_allowed is not used (Ore Brain's own logins are the allowed list) but the library expects it.</summary>
    public static async Task EnsureTablesAsync(IServiceProvider sp)
    {
        if (!On(sp.GetRequiredService<IConfiguration>())) return;
        using var c = sp.GetRequiredService<SqlDb>().Open();
        await c.ExecuteAsync(@"
IF OBJECT_ID('dbo.bridge_passes') IS NULL
    CREATE TABLE dbo.bridge_passes (
        pass_id  varchar(40) NOT NULL CONSTRAINT PK_bridge_passes PRIMARY KEY,
        used_utc datetime2(0) NOT NULL CONSTRAINT DF_bridge_passes_used DEFAULT SYSUTCDATETIME());
IF OBJECT_ID('dbo.bridge_allowed') IS NULL
BEGIN
    CREATE TABLE dbo.bridge_allowed (
        allowed_id    int IDENTITY(1,1) NOT NULL CONSTRAINT PK_bridge_allowed PRIMARY KEY,
        email         nvarchar(256) NOT NULL,
        name          nvarchar(150) NULL,
        active        bit NOT NULL CONSTRAINT DF_bridge_allowed_active DEFAULT 1,
        added_utc     datetime2(0) NOT NULL CONSTRAINT DF_bridge_allowed_added DEFAULT SYSUTCDATETIME(),
        last_used_utc datetime2(0) NULL,
        wm_user_id    bigint NULL);
    CREATE UNIQUE INDEX UX_bridge_allowed_email ON dbo.bridge_allowed (email);
END");
    }

    /// <summary>Pages that wear the CMS site's header and footer: not the full-screen map and 3D pages, not Admin, not /embed.</summary>
    public static bool Wraps(HttpContext ctx)
    {
        var p = ctx.Request.Path;
        return !(p.StartsWithSegments("/map") || p.StartsWithSegments("/Admin") || p.StartsWithSegments("/embed"));
    }

    static readonly string[] Moved = ["/terms", "/contact"];

    /// <summary>After ClientSites.Middleware: the public pages that moved to the CMS, and "/" = the map. GET only, so a contact form
    /// posted to the old page still lands.</summary>
    public static async Task MovedPages(HttpContext ctx, Func<Task> next)
    {
        if (HttpMethods.IsGet(ctx.Request.Method) && SiteUrl(ctx.RequestServices.GetRequiredService<IConfiguration>()) is { } site)
        {
            var path = ctx.Request.Path.Value?.TrimEnd('/') is { Length: > 0 } v ? v.ToLowerInvariant() : "/";
            if (path == "/") { ctx.Response.Redirect("/map"); return; }
            if (Moved.Contains(path)) { ctx.Response.Redirect(site + path); return; }
        }
        await next();
    }

    /// <summary>Frame rules: /embed pages may sit inside the CMS site's pages; everything else only inside our own.</summary>
    public static string FrameAncestors(HttpContext ctx, IConfiguration cfg) =>
        ctx.Request.Path.StartsWithSegments("/embed") && cfg["Embed:FrameAncestors"] is { Length: > 0 } fa ? "'self' " + fa.Trim() : "'self'";

    public static void Map(WebApplication app)
    {
        app.MapAppHealth();   // /health: "ok" or 503 (the library's; /healthz stays)
        if (!On(app.Configuration)) return;
        app.MapConnectedPing();   // /connected/ping: WM's "Test connection" button (Setup > Connected apps)

        // The card on the CMS dashboard. WM asks with a signed one-time server token (use "summary"). Counts only, never names.
        app.MapGet("/connected/summary", async (HttpRequest req, Bridge bridge, AppDbContext db, UserManager<IdentityUser> users, ILogger<Bridge> log) =>
        {
            var (data, problem) = bridge.CheckServer(Bridge.FromAuthorization(req), "summary");
            if (data == null) { log.LogWarning("Dashboard summary refused: {Problem}", problem); return Results.Unauthorized(); }
            var sets = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.CountAsync(db.HighlightSets);
            var partners = (await users.GetUsersInRoleAsync(Seeder.DataRoomRole)).Count;
            var leads = 0;
            try { using var c = req.HttpContext.RequestServices.GetRequiredService<SqlDb>().Open();
                  leads = await c.ExecuteScalarAsync<int>("IF OBJECT_ID('dbo.ReportLeads') IS NULL SELECT 0 ELSE SELECT COUNT(*) FROM dbo.ReportLeads"); }
            catch (Microsoft.Data.SqlClient.SqlException) { }
            req.HttpContext.Response.Headers.CacheControl = "no-store";
            return Results.Json(new ConnectedSummary("Ore Brain",
            [
                new("Highlight sets", sets.ToString("N0")),
                new("Partner logins", partners.ToString("N0")),
                new("Free-report leads", leads.ToString("N0")),
            ], new ConnectedLink("Open the map", "/map")));
        }).AllowAnonymous();
    }
}
