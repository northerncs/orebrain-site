using System.Security.Claims;
using OreBrain.Data;
using Microsoft.EntityFrameworkCore;

namespace OreBrain.Services;

/// <summary>
/// Saved views on the server (owner 2026-10-17, development notes section 2): the Ore Brain map's "Saved" list (/map).
/// A saved view is the viewer's address (addr() in Pages/Map/Index.cshtml: view, place, line, changed layers, selection, depth).
///  * Global views: made by an owner (Admin), listed for every visitor, anonymous included.
///  * User views: made by any signed-in visitor (partner or owner), listed only for that user.
/// Anonymous visitors keep their views in their own browser (localStorage), as before.
/// The table is made here with plain SQL on both databases (no EF migration: it is a small side table), like Index_Documents.
/// Writes need the X-KG-View header, which a cross-site form cannot send (blocks CSRF against the auth cookie).
/// </summary>
public static class SavedViews
{
    const string Header = "X-KG-View";
    /// <summary>The shared view the site's Ore Brain map buttons open (/map/start).</summary>
    public const string StartViewName = "Property Viewer Button View";
    public record ViewIn(string? Name, string? Q, bool Global);
    const string SplitKey = "split:";

    public class Row
    {
        public int Id { get; set; }
        public string OwnerId { get; set; } = "";
        public string? OwnerName { get; set; }
        public string Name { get; set; } = "";
        public string Query { get; set; } = "";
        public bool IsGlobal { get; set; }
        public DateTime CreatedUtc { get; set; }
    }

    static string? Me(ClaimsPrincipal u) => u.Identity?.IsAuthenticated == true ? u.FindFirstValue(ClaimTypes.NameIdentifier) ?? u.Identity?.Name : null;
    static bool IsOwner(ClaimsPrincipal u) => u.IsInRole(Seeder.AdminRole);

    public static async Task EnsureTableAsync(AppDbContext db)
    {
        await db.Database.ExecuteSqlRawAsync(db.Database.IsSqlServer()
            ? "IF OBJECT_ID('dbo.SavedViews') IS NULL BEGIN " +
              "CREATE TABLE dbo.SavedViews (Id int IDENTITY(1,1) NOT NULL PRIMARY KEY, OwnerId nvarchar(450) NOT NULL, OwnerName nvarchar(256) NULL, " +
              "Name nvarchar(80) NOT NULL, Query nvarchar(2000) NOT NULL, IsGlobal bit NOT NULL, CreatedUtc datetime2 NOT NULL); " +
              "CREATE INDEX IX_SavedViews_OwnerId ON dbo.SavedViews (OwnerId); END"
            : "CREATE TABLE IF NOT EXISTS SavedViews (Id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT, OwnerId TEXT NOT NULL, OwnerName TEXT NULL, " +
              "Name TEXT NOT NULL, Query TEXT NOT NULL, IsGlobal INTEGER NOT NULL, CreatedUtc TEXT NOT NULL);" +
              "CREATE INDEX IF NOT EXISTS IX_SavedViews_OwnerId ON SavedViews (OwnerId);");
    }

    public static void MapSavedViews(this WebApplication app)
    {
        app.MapGet("/api/saved-views", async (ClaimsPrincipal user, AppDbContext db, HttpContext http, IWebHostEnvironment env) =>
        {
            http.Response.Headers.CacheControl = "private, no-store";
            var me = Me(user) ?? ""; bool owner = IsOwner(user);
            var rows = await db.Database.SqlQuery<Row>(
                $"SELECT Id, OwnerId, OwnerName, Name, Query, IsGlobal, CreatedUtc FROM SavedViews WHERE IsGlobal = {true} OR OwnerId = {me}")
                .ToListAsync();
            // TODO (Modify): kirklandgold.com trims an owner's shared view to the visitor's level here (map layers they may not see).
            // Ore Brain has no layer catalogue yet; add the trim when the province map's layers exist.
            Func<string, bool>? ok = null;
            return Results.Json(new
            {
                canSave = me != "", canShare = owner,
                views = rows.OrderByDescending(r => r.IsGlobal).ThenBy(r => r.CreatedUtc).Select(r => new
                {
                    r.Id, r.Name, q = r.Query, global = r.IsGlobal,
                    editable = r.OwnerId == me || (owner && r.IsGlobal),
                    by = owner && r.IsGlobal ? r.OwnerName : null,   // who shared it: owners only
                    t = r.CreatedUtc.ToString("yyyy-MM-dd"),
                }),
            });
        });

        app.MapPost("/api/saved-views", async (ViewIn x, ClaimsPrincipal user, AppDbContext db, HttpContext http) =>
        {
            if (!http.Request.Headers.ContainsKey(Header)) return Results.BadRequest();
            if (Me(user) is not { } me) return Results.Unauthorized();
            if (x.Global && !IsOwner(user)) return Results.Forbid();   // only owners share a view with everyone
            var name = (x.Name ?? "").Trim(); var q = (x.Q ?? "").Trim().TrimStart('?');
            if (name.Length is 0 or > 80 || q.Length is 0 or > 2000) return Results.BadRequest("Check the name and view.");
            await db.Database.ExecuteSqlAsync(
                $"INSERT INTO SavedViews (OwnerId, OwnerName, Name, Query, IsGlobal, CreatedUtc) VALUES ({me}, {user.Identity?.Name}, {name}, {q}, {x.Global}, {DateTime.UtcNow})");
            return Results.NoContent();
        });

        // the Ore Brain map button's start view (owner 2026-10-21: "Can the property viewer button go to a preset view called
        // 'Property Viewer Button View'"): /map/start opens the newest global view with that name – an owner changes where the
        // button goes by saving a view under the same name, shared with everyone. apply=1 makes /map apply the whole address
        // (the 3D camera too) once its views are ready. No such view: the plain /map.
        app.MapGet("/map/start", async (AppDbContext db, ClaimsPrincipal user) =>
        {
            // (owner 2026-12-09: a signed-in investor with their own start layers – Welcome.cs, set from /map's "which investor" picker –
            // opens those instead of everyone's)
            if (await Welcome.OwnStartAsync(db, user) is { } own) return Results.Redirect("/map?" + own + "&apply=1");
            const string Name = StartViewName;
            var rows = await db.Database.SqlQuery<Row>(
                $"SELECT Id, OwnerId, OwnerName, Name, Query, IsGlobal, CreatedUtc FROM SavedViews WHERE IsGlobal = {true} AND Name = {Name}").ToListAsync();
            var q = rows.OrderByDescending(r => r.CreatedUtc).FirstOrDefault()?.Query;
            if (string.IsNullOrWhiteSpace(q)) return Results.Redirect("/map");
            var u = System.Web.HttpUtility.ParseQueryString(q.TrimStart('?')); u.Set("apply", "1");
            return Results.Redirect("/map?" + u);
        });

        // a signed-in visitor's own split-screen layouts (owner 2026-10-30, the Split box: kg-split.js) – rows of this table under
        // OwnerId "split:<user>", so they never show in the Saved list; Query = the layout as map-viewer.js writes it in &split=
        app.MapGet("/api/split-layouts", async (ClaimsPrincipal user, AppDbContext db, HttpContext http) =>
        {
            http.Response.Headers.CacheControl = "private, no-store";
            if (Me(user) is not { } me) return Results.Json(new { canSave = false, layouts = Array.Empty<object>() });
            var key = SplitKey + me;
            var rows = await db.Database.SqlQuery<Row>(
                $"SELECT Id, OwnerId, OwnerName, Name, Query, IsGlobal, CreatedUtc FROM SavedViews WHERE OwnerId = {key}").ToListAsync();
            return Results.Json(new { canSave = true, layouts = rows.OrderBy(r => r.CreatedUtc).Select(r => new { r.Id, r.Name, q = r.Query }) });
        });
        app.MapPost("/api/split-layouts", async (ViewIn x, ClaimsPrincipal user, AppDbContext db, HttpContext http) =>
        {
            if (!http.Request.Headers.ContainsKey(Header)) return Results.BadRequest();
            if (Me(user) is not { } me) return Results.Unauthorized();
            var name = (x.Name ?? "").Trim(); var q = (x.Q ?? "").Trim();
            if (name.Length is 0 or > 80 || q.Length is 0 or > 200 || !System.Text.RegularExpressions.Regex.IsMatch(q, "^[a-z0-9._]+$")) return Results.BadRequest("Check the name and layout.");
            var key = SplitKey + me;
            await db.Database.ExecuteSqlAsync($"DELETE FROM SavedViews WHERE OwnerId = {key} AND Name = {name}");   // (the same name: replaced)
            await db.Database.ExecuteSqlAsync(
                $"INSERT INTO SavedViews (OwnerId, OwnerName, Name, Query, IsGlobal, CreatedUtc) VALUES ({key}, {user.Identity?.Name}, {name}, {q}, {false}, {DateTime.UtcNow})");
            return Results.NoContent();
        });
        app.MapDelete("/api/split-layouts/{id:int}", async (int id, ClaimsPrincipal user, AppDbContext db, HttpContext http) =>
        {
            if (!http.Request.Headers.ContainsKey(Header)) return Results.BadRequest();
            if (Me(user) is not { } me) return Results.Unauthorized();
            var key = SplitKey + me;
            int n = await db.Database.ExecuteSqlAsync($"DELETE FROM SavedViews WHERE Id = {id} AND OwnerId = {key}");
            return n > 0 ? Results.NoContent() : Results.NotFound();
        });

        app.MapDelete("/api/saved-views/{id:int}", async (int id, ClaimsPrincipal user, AppDbContext db, HttpContext http) =>
        {
            if (!http.Request.Headers.ContainsKey(Header)) return Results.BadRequest();
            if (Me(user) is not { } me) return Results.Unauthorized();
            // your own views, or (owners) any global view
            int n = IsOwner(user)
                ? await db.Database.ExecuteSqlAsync($"DELETE FROM SavedViews WHERE Id = {id} AND (OwnerId = {me} OR IsGlobal = {true})")
                : await db.Database.ExecuteSqlAsync($"DELETE FROM SavedViews WHERE Id = {id} AND OwnerId = {me}");
            return n > 0 ? Results.NoContent() : Results.NotFound();
        });
    }
}
