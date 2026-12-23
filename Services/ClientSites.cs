using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using OreBrain.Data;

namespace OreBrain.Services;

/// <summary>
/// Client sites ("Promote your property", 2026-12-23): a highlight set's public profile pages and the client's own domains.
///  * Pages: /properties/{set} (the set) and /properties/{set}/{property} (one property: commodity, area, claim numbers, hand-checked
///    results with report + page). The address uses the set's slug; the property part is made from its name. /m/{set} is a short link
///    that forwards (301) to /properties/{set}. The canonical address is always on orebrain.ca (Site:CanonicalBase), so a client
///    domain counts as a copy and the search credit stays with orebrain.ca.
///  * Public or not: a set's pages are public only when Admin › Client sites marks it "Published"; otherwise only logins that may
///    open the set see them. The 3D view and the map stay behind the sign-in either way. The whole site is still noindex.
///  * Client domains: hosts (e.g. stardust.orebrain.ca, 3d.stardustmetal.com) that open straight on that set: "/" shows its
///    profile page and the set switch is held to that set (HighlightSets.CurrentAsync). DNS + certificate are set up on the server.
/// Data: runtime table dbo.ClientSites (SetSlug, Published, Hosts = comma list), made on first use; cached for a minute.
/// </summary>
public static class ClientSites
{
    public sealed record Site(string SetSlug, bool Published, string[] Hosts, bool Has3D = true);

    static List<Site>? cache;
    static DateTime cachedUtc;
    static readonly SemaphoreSlim gate = new(1, 1);
    static bool made;

    static async Task EnsureAsync(AppDbContext db)
    {
        if (made) return;
        await db.Database.ExecuteSqlRawAsync("IF OBJECT_ID('dbo.ClientSites') IS NULL CREATE TABLE dbo.ClientSites (" +
            "SetSlug nvarchar(60) NOT NULL PRIMARY KEY, Published bit NOT NULL DEFAULT 0, Hosts nvarchar(1000) NULL, UpdatedUtc datetime2 NOT NULL)");
        // 3D add-on (2026-12-23): off = the set's logins get the 2D map only. No row, or an old row, = on.
        await db.Database.ExecuteSqlRawAsync("IF COL_LENGTH('dbo.ClientSites', 'Has3D') IS NULL ALTER TABLE dbo.ClientSites ADD Has3D bit NOT NULL CONSTRAINT DF_ClientSites_Has3D DEFAULT 1");
        made = true;
    }

    public static async Task<List<Site>> AllAsync(AppDbContext db)
    {
        if (cache is not null && DateTime.UtcNow - cachedUtc < TimeSpan.FromMinutes(1)) return cache;
        await gate.WaitAsync();
        try
        {
            if (cache is not null && DateTime.UtcNow - cachedUtc < TimeSpan.FromMinutes(1)) return cache;
            await EnsureAsync(db);
            var list = new List<Site>();
            var conn = db.Database.GetDbConnection();
            bool open = conn.State == System.Data.ConnectionState.Open;
            if (!open) await conn.OpenAsync();
            try
            {
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT SetSlug, Published, Hosts, Has3D FROM dbo.ClientSites";
                using var r = await cmd.ExecuteReaderAsync();
                while (await r.ReadAsync())
                    list.Add(new Site(r.GetString(0), r.GetBoolean(1), SplitHosts(r.IsDBNull(2) ? null : r.GetString(2)), r.GetBoolean(3)));
            }
            finally { if (!open) await conn.CloseAsync(); }
            cache = list; cachedUtc = DateTime.UtcNow;
            return list;
        }
        finally { gate.Release(); }
    }

    public static async Task SaveAsync(AppDbContext db, string setSlug, bool published, string? hosts, bool has3D = true)
    {
        await EnsureAsync(db);
        var clean = string.Join(",", SplitHosts(hosts));
        await db.Database.ExecuteSqlRawAsync(
            "MERGE dbo.ClientSites t USING (SELECT @s AS SetSlug) s ON t.SetSlug = s.SetSlug " +
            "WHEN MATCHED THEN UPDATE SET Published = @p, Hosts = @h, Has3D = @d, UpdatedUtc = SYSUTCDATETIME() " +
            "WHEN NOT MATCHED THEN INSERT (SetSlug, Published, Hosts, Has3D, UpdatedUtc) VALUES (@s, @p, @h, @d, SYSUTCDATETIME());",
            new SqlParameter("@s", setSlug), new SqlParameter("@p", published), new SqlParameter("@h", clean.Length == 0 ? DBNull.Value : clean),
            new SqlParameter("@d", has3D));
        cache = null;
    }

    /// <summary>Host names only: lower case, no scheme, port or path; letters, digits, dots and dashes.</summary>
    public static string[] SplitHosts(string? text) => (text ?? "").Split([',', ' ', '\n', '\r', ';'], StringSplitOptions.RemoveEmptyEntries)
        .Select(h => Regex.Replace(h.Trim().ToLowerInvariant(), @"^https?://", "").Split('/', ':')[0])
        .Where(h => Regex.IsMatch(h, @"^[a-z0-9]([a-z0-9-]*[a-z0-9])?(\.[a-z0-9]([a-z0-9-]*[a-z0-9])?)+$") && h != "orebrain.ca" && h != "www.orebrain.ca")
        .Distinct().ToArray();

    /// <summary>The set slug this request's host opens on, or null (orebrain.ca itself, localhost, any unknown host).</summary>
    public static async Task<string?> SlugForHostAsync(HttpContext h, AppDbContext db)
    {
        const string key = "OB.HostSet";
        if (h.Items.TryGetValue(key, out var v)) return v as string;
        var host = h.Request.Host.Host.ToLowerInvariant();
        string? slug = null;
        if (host.Contains('.') && host is not "orebrain.ca" and not "www.orebrain.ca")
            slug = (await AllAsync(db)).FirstOrDefault(s => s.Hosts.Contains(host))?.SetSlug;
        h.Items[key] = slug;
        return slug;
    }

    /// <summary>A property's part of the address, from its name: "McGarry (with the Kerr-Addison tailings)" → "mcgarry-with-the-kerr-addison-tailings".</summary>
    public static string Slug(string name)
    {
        var s = Regex.Replace(name.ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormD), @"\p{Mn}", "");
        s = Regex.Replace(s, @"[^a-z0-9]+", "-").Trim('-');
        return s.Length > 80 ? s[..80].TrimEnd('-') : s;
    }

    public static string CanonicalBase(IConfiguration cfg) => (cfg["Site:CanonicalBase"] ?? "https://orebrain.ca").TrimEnd('/');

    /// <summary>The set behind /properties/{slug} if this visitor may see its pages: published, or a set they may open. Null = 404.</summary>
    public static async Task<(HighlightSet? set, bool published)> OpenSetAsync(HttpContext h, AppDbContext db, string slug)
    {
        var set = await db.HighlightSets.AsNoTracking().FirstOrDefaultAsync(s => s.Slug == slug);
        if (set is null) return (null, false);
        var published = (await AllAsync(db)).Any(s => s.SetSlug == slug && s.Published);
        if (published) return (set, true);
        var allowed = await HighlightSets.AllowedAsync(h, db);
        return allowed.Any(s => s.Id == set.Id) ? (set, false) : (null, false);
    }

    /// <summary>True when the set has the 3D add-on (no row = on).</summary>
    public static async Task<bool> SetHas3DAsync(AppDbContext db, string slug) =>
        (await AllAsync(db)).FirstOrDefault(s => s.SetSlug == slug)?.Has3D ?? true;

    /// <summary>May this visitor open the 3D view now? Admins always; anyone else unless the set that is on has 3D switched off.</summary>
    public static async Task<bool> ThreeDAllowedAsync(HttpContext h, AppDbContext db)
    {
        if (h.User.IsInRole(Seeder.AdminRole)) return true;
        var set = await HighlightSets.CurrentAsync(h, db);
        return set is null || await SetHas3DAsync(db, set.Slug);
    }

    /// <summary>After UseAuthorization: the 3D page and its data (/map/3d, /api/3d/*, /api/pack/*) for sets without the 3D add-on. The page goes to
    /// /3d-not-included; the data answers 403.</summary>
    public static async Task ThreeDGate(HttpContext ctx, Func<Task> next)
    {
        var path = ctx.Request.Path;
        if (path.StartsWithSegments("/map/3d") || path.StartsWithSegments("/api/3d") || path.StartsWithSegments("/api/pack"))
        {
            var db = ctx.RequestServices.GetRequiredService<AppDbContext>();
            if (!await ThreeDAllowedAsync(ctx, db))
            {
                if (path.StartsWithSegments("/api")) ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                else ctx.Response.Redirect("/3d-not-included");
                return;
            }
        }
        await next();
    }

    /// <summary>Before routing: on a client domain, "/" shows the set's profile page.</summary>
    public static async Task Middleware(HttpContext ctx, Func<Task> next)
    {
        if (ctx.Request.Path == "/" && HttpMethods.IsGet(ctx.Request.Method))
        {
            var db = ctx.RequestServices.GetRequiredService<AppDbContext>();
            if (await SlugForHostAsync(ctx, db) is { } slug) ctx.Request.Path = "/properties/" + slug;
        }
        await next();
    }

    public static void Map(WebApplication app)
    {
        // the short link: /m/{set} forwards for good to the full address
        // (/m/stardust finds stardust-metal: the set whose slug is it, else the only one starting with it)
        app.MapGet("/m/{slug}", async (AppDbContext db, string slug) =>
        {
            slug = slug.ToLowerInvariant();
            var slugs = await db.HighlightSets.AsNoTracking().Select(s => s.Slug).ToListAsync();
            var hit = slugs.Contains(slug) ? slug : slugs.Where(s => s.StartsWith(slug + "-")).ToList() is [var one] ? one : null;
            return hit is null ? Results.NotFound() : Results.Redirect("/properties/" + Uri.EscapeDataString(hit), permanent: true);
        });

        // "Open in 3D" from a profile page: switch to the set (if this login may open it) and go to its 3D view; sign-in first
        app.MapGet("/properties/{slug}/{prop}/3d", async (HttpContext h, AppDbContext db, string slug, string prop) =>
        {
            if (h.User.Identity?.IsAuthenticated != true) return Results.Challenge();
            var set = (await HighlightSets.AllowedAsync(h, db)).FirstOrDefault(s => s.Slug == slug);
            if (set is null) return Results.NotFound();
            var names = await db.HighlightProperties.AsNoTracking().Where(p => p.SetId == set.Id).Select(p => p.Name).ToListAsync();
            var name = names.FirstOrDefault(n => Slug(n) == prop);
            if (name is null) return Results.NotFound();
            if (!h.User.IsInRole(Seeder.AdminRole) && !await SetHas3DAsync(db, set.Slug)) return Results.Redirect("/3d-not-included");
            h.Response.Cookies.Append(HighlightSets.Cookie, set.Slug, new CookieOptions
            {
                HttpOnly = true, IsEssential = true, SameSite = SameSiteMode.Lax, Secure = h.Request.IsHttps, MaxAge = TimeSpan.FromDays(365),
            });
            return Results.Redirect("/map/3d?p=" + Uri.EscapeDataString(name));
        });
    }
}
