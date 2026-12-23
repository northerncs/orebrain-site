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
        // on a client's own domain (Admin › Client sites) that client's set is held on, whatever the switch says
        if (await ClientSites.SlugForHostAsync(h, db) is { } hostSlug && allowed.Any(s => s.Slug == hostSlug)) want = hostSlug;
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

        // the map's data for the set that is on: each property's outline (simplified) or centre, name and kind - never holders
        app.MapGet("/api/set/map", async (HttpContext h, AppDbContext db) =>
        {
            var set = await CurrentAsync(h, db);
            if (set is null) return Results.NotFound();
            var props = await db.HighlightProperties.AsNoTracking().Where(p => p.SetId == set.Id).OrderBy(p => p.IsNeighbour).ThenBy(p => p.SortOrder).ToListAsync();
            var feats = new System.Text.Json.Nodes.JsonArray();
            foreach (var p in props)
            {
                var geom = p.Outline is { IsEmpty: false } o
                    ? GeoJson(NetTopologySuite.Simplify.TopologyPreservingSimplifier.Simplify(o, 0.0002))
                    : p.Lat is { } lat && p.Lon is { } lon ? new System.Text.Json.Nodes.JsonObject { ["type"] = "Point", ["coordinates"] = new System.Text.Json.Nodes.JsonArray(lon, lat) } : null;
                feats.Add(new System.Text.Json.Nodes.JsonObject
                {
                    ["type"] = "Feature", ["geometry"] = geom,
                    ["properties"] = new System.Text.Json.Nodes.JsonObject
                    {
                        ["name"] = p.Name, ["nbr"] = p.IsNeighbour, ["op"] = p.Operator, ["ticker"] = p.Ticker, ["commodity"] = p.Commodity,
                        ["area"] = p.Area, ["confirmed"] = p.Confirmed, ["lat"] = p.Lat, ["lon"] = p.Lon,
                    },
                });
            }
            h.Response.Headers.CacheControl = "private, no-store";
            return Results.Json(new
            {
                set = new { set.Name, set.Slug, main = CleanColour(set.ColourMain), accent = CleanColour(set.ColourAccent), neighbour = CleanColour(set.ColourNeighbour) },
                geo = new System.Text.Json.Nodes.JsonObject { ["type"] = "FeatureCollection", ["features"] = feats },
            });
        }).RequireAuthorization("DataRoom");

        // the own ground (not neighbours) of the OTHER sets this visitor may open, for the claims layer (2026-12-22, Graham: "Highlight Eby-Otto").
        // Same access rule as the set switch: a login granted only Ore Group never gets Kirkland Gold's ground. Names and outlines only, never holders.
        app.MapGet("/api/set/others", async (HttpContext h, AppDbContext db) =>
        {
            var cur = await CurrentAsync(h, db);
            var ids = (await AllowedAsync(h, db)).Where(s => cur is null || s.Id != cur.Id).ToDictionary(s => s.Id);
            var props = await db.HighlightProperties.AsNoTracking().Where(p => ids.Keys.Contains(p.SetId) && !p.IsNeighbour && p.Outline != null).OrderBy(p => p.SetId).ThenBy(p => p.SortOrder).ToListAsync();
            var feats = new System.Text.Json.Nodes.JsonArray();
            foreach (var p in props)
            {
                if (p.Outline is not { IsEmpty: false } o) continue;
                var s = ids[p.SetId];
                feats.Add(new System.Text.Json.Nodes.JsonObject
                {
                    ["type"] = "Feature", ["geometry"] = GeoJson(NetTopologySuite.Simplify.TopologyPreservingSimplifier.Simplify(o, 0.0002)),
                    ["properties"] = new System.Text.Json.Nodes.JsonObject { ["name"] = p.Name, ["set"] = s.Name, ["slug"] = s.Slug, ["lat"] = p.Lat, ["lon"] = p.Lon },
                });
            }
            h.Response.Headers.CacheControl = "private, no-store";
            return Results.Json(new System.Text.Json.Nodes.JsonObject { ["type"] = "FeatureCollection", ["features"] = feats });
        }).RequireAuthorization("DataRoom");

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

    /// <summary>Polygon / MultiPolygon → GeoJSON geometry ([lon, lat], 5 decimals ≈ 1 m).</summary>
    internal static System.Text.Json.Nodes.JsonObject? GeoJson(NetTopologySuite.Geometries.Geometry g)
    {
        System.Text.Json.Nodes.JsonArray Ring(NetTopologySuite.Geometries.LineString r) =>
            new(r.Coordinates.Select(c => (System.Text.Json.Nodes.JsonNode)new System.Text.Json.Nodes.JsonArray(Math.Round(c.X, 5), Math.Round(c.Y, 5))).ToArray());
        System.Text.Json.Nodes.JsonArray Poly(NetTopologySuite.Geometries.Polygon p) =>
            new(new[] { (System.Text.Json.Nodes.JsonNode)Ring(p.Shell) }.Concat(p.Holes.Select(x => (System.Text.Json.Nodes.JsonNode)Ring(x))).ToArray());
        var polys = g switch
        {
            NetTopologySuite.Geometries.Polygon p => [p],
            NetTopologySuite.Geometries.GeometryCollection c => c.Geometries.OfType<NetTopologySuite.Geometries.Polygon>().ToList(),
            _ => new List<NetTopologySuite.Geometries.Polygon>(),
        };
        if (polys.Count == 0) return null;
        return new System.Text.Json.Nodes.JsonObject
        {
            ["type"] = "MultiPolygon",
            ["coordinates"] = new System.Text.Json.Nodes.JsonArray(polys.Select(p => (System.Text.Json.Nodes.JsonNode)Poly(p)).ToArray()),
        };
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
        string.Join("\n", claims.Where(c => c.Source != "mlas").OrderBy(c => c.Kind).ThenBy(c => c.Number).Select(c => c.Kind == "claim" ? c.Number : $"{c.Kind} {c.Number}"));

    /// <summary>A colour typed in Admin: #rgb or #rrggbb only (it goes into a style attribute).</summary>
    public static string? CleanColour(string? c) =>
        c is not null && System.Text.RegularExpressions.Regex.IsMatch(c.Trim(), "^#([0-9a-fA-F]{3}|[0-9a-fA-F]{6})$") ? c.Trim() : null;
}
