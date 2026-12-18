using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using OreBrain.Data;

namespace OreBrain.Services;

/// <summary>Which highlight sets a visitor may open, which one is on now (the set switch), and the walled-off set documents.
/// Rules (ore-brain-plan.md §3): Admins see every set; any other signed-in login sees the sets it was granted plus sets marked
/// "all signed-in"; visitors who aren't signed in see none (plain Ore Brain). A set's documents need a grant (or Admin), always.</summary>
public static class HighlightSets
{
    public const string Cookie = "ob_set";
    const string ItemKey = "OB.CurrentSet";

    static bool IsAdmin(HttpContext h) => h.User.IsInRole(Seeder.AdminRole);
    static string? UserId(HttpContext h) => h.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;

    /// <summary>The sets this visitor may open, in menu order.</summary>
    public static async Task<List<HighlightSet>> AllowedAsync(HttpContext h, AppDbContext db)
    {
        if (h.User.Identity?.IsAuthenticated != true) return [];
        var q = db.HighlightSets.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Name);
        if (IsAdmin(h)) return await q.ToListAsync();
        var uid = UserId(h) ?? "";
        var granted = db.HighlightSetAccess.Where(a => a.UserId == uid).Select(a => a.SetId);
        return await q.Where(s => s.Visibility == SetVisibility.AllSignedIn || granted.Contains(s.Id)).ToListAsync();
    }

    /// <summary>The set that is on now: the switch's cookie if still allowed, else the default set, else the first allowed; null for
    /// visitors with no set (they get plain Ore Brain). Worked out once per request.</summary>
    public static async Task<HighlightSet?> CurrentAsync(HttpContext h, AppDbContext db)
    {
        if (h.Items.TryGetValue(ItemKey, out var c)) return c as HighlightSet;
        var allowed = await AllowedAsync(h, db);
        var want = h.Request.Cookies[Cookie];
        var set = allowed.FirstOrDefault(s => s.Slug == want) ?? allowed.FirstOrDefault(s => s.IsDefault) ?? allowed.FirstOrDefault();
        h.Items[ItemKey] = set;
        return set;
    }

    /// <summary>True when this visitor may see the set's private documents: a grant for that set, or Admin. "All signed-in" sets
    /// don't open their documents to everyone.</summary>
    public static async Task<bool> CanSeeDocsAsync(HttpContext h, AppDbContext db, int setId)
    {
        if (h.User.Identity?.IsAuthenticated != true) return false;
        if (IsAdmin(h)) return true;
        var uid = UserId(h) ?? "";
        return await db.HighlightSetAccess.AnyAsync(a => a.SetId == setId && a.UserId == uid);
    }

    /// <summary>Where a set's documents are kept: App_Data\set-docs\{setId}\ (never in wwwroot, never published).</summary>
    public static string DocFolder(IWebHostEnvironment env, int setId) => Path.Combine(env.ContentRootPath, "App_Data", "set-docs", setId.ToString());

    public static void Map(WebApplication app)
    {
        // the set switch: a form post from the header; only a set this visitor may open is remembered
        app.MapPost("/set/switch", async (HttpContext h, AppDbContext db, IAntiforgery af) =>
        {
            if (!await af.IsRequestValidAsync(h)) return Results.BadRequest();
            var form = await h.Request.ReadFormAsync();
            var slug = form["slug"].ToString();
            var back = form["back"].ToString();
            if (string.IsNullOrEmpty(back) || !back.StartsWith('/') || back.StartsWith("//") || back.StartsWith("/\\")) back = "/";
            if ((await AllowedAsync(h, db)).Any(s => s.Slug == slug))
                h.Response.Cookies.Append(Cookie, slug, new CookieOptions
                {
                    HttpOnly = true, IsEssential = true, SameSite = SameSiteMode.Lax, Secure = h.Request.IsHttps, MaxAge = TimeSpan.FromDays(365),
                });
            return Results.Redirect(back);
        }).RequireAuthorization();

        // a set's private document: only with a grant for that set (or Admin); hidden ones only for Admins
        app.MapGet("/set-docs/{id:int}", async (int id, HttpContext h, AppDbContext db, IWebHostEnvironment env) =>
        {
            var d = await db.HighlightDocs.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
            if (d is null || (d.Hidden && !IsAdmin(h)) || !await CanSeeDocsAsync(h, db, d.SetId)) return Results.NotFound();
            var file = Path.Combine(DocFolder(env, d.SetId), d.StoredName);
            if (!File.Exists(file)) return Results.NotFound();
            h.Response.Headers.CacheControl = "private, no-store";
            return Results.File(file, d.ContentType ?? "application/octet-stream", d.FileName);
        }).RequireAuthorization();
    }

    /// <summary>Claim numbers typed in Admin: one per line or comma separated; "lease 123" / "patent 123" set the kind.</summary>
    public static List<HighlightClaim> ParseClaims(string? text)
    {
        var list = new List<HighlightClaim>();
        foreach (var raw in (text ?? "").Split(['\n', ',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = raw.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var kind = "claim";
            if (parts.Length > 1 && parts[0].ToLowerInvariant() is "lease" or "patent" or "claim") { kind = parts[0].ToLowerInvariant(); parts = parts[1..]; }
            var num = string.Join(' ', parts);
            if (num.Length is > 0 and <= 40 && !list.Any(c => c.Number.Equals(num, StringComparison.OrdinalIgnoreCase)))
                list.Add(new HighlightClaim { Number = num, Kind = kind });
        }
        return list;
    }

    public static string ClaimsText(IEnumerable<HighlightClaim> claims) =>
        string.Join("\n", claims.OrderBy(c => c.Kind).ThenBy(c => c.Number).Select(c => c.Kind == "claim" ? c.Number : $"{c.Kind} {c.Number}"));

    /// <summary>A colour typed in Admin: #rgb or #rrggbb only (it goes into a style attribute).</summary>
    public static string? CleanColour(string? c) =>
        c is not null && System.Text.RegularExpressions.Regex.IsMatch(c.Trim(), "^#([0-9a-fA-F]{3}|[0-9a-fA-F]{6})$") ? c.Trim() : null;
}
