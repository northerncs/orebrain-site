using System.Collections.Concurrent;
using System.Security.Claims;
using OreBrain.Data;
using Microsoft.EntityFrameworkCore;

namespace OreBrain.Services;

/// <summary>Last used (owner 2026-11-02: "Last sign in should be last used, so the last action done"): when each signed-in login last
/// did anything on the site – owners too. One plain-SQL row per login (<c>UserLastUsed</c>: UserId, LastUtc), written at most every
/// <see cref="Every"/> per login, so it never fills the database. Admin › Users shows it, together with older signs of use
/// (AccessLogs rows, partner visits) from before this table existed.</summary>
public static class LastUsed
{
    static readonly TimeSpan Every = TimeSpan.FromMinutes(2);
    static readonly ConcurrentDictionary<string, DateTime> Written = new();
    static volatile bool made;

    public static async Task Middleware(HttpContext http, RequestDelegate next)
    {
        await next(http);
        if (http.User.FindFirstValue(ClaimTypes.NameIdentifier) is not { Length: > 0 } id) return;
        var now = DateTime.UtcNow;
        if (Written.TryGetValue(id, out var last) && now - last < Every) return;
        Written[id] = now;
        try
        {
            var db = http.RequestServices.GetRequiredService<AppDbContext>();
            await EnsureAsync(db);
            if (db.Database.IsSqlServer())
                await db.Database.ExecuteSqlAsync($"""
                    UPDATE dbo.UserLastUsed SET LastUtc = {now} WHERE UserId = {id};
                    IF @@ROWCOUNT = 0 INSERT INTO dbo.UserLastUsed (UserId, LastUtc) VALUES ({id}, {now});
                    """);
            else
                await db.Database.ExecuteSqlAsync($"INSERT OR REPLACE INTO UserLastUsed (UserId, LastUtc) VALUES ({id}, {now})");
        }
        catch (Exception e) { http.RequestServices.GetRequiredService<ILogger<AppDbContext>>().LogWarning(e, "Last used not recorded"); }
    }

    public static async Task EnsureAsync(AppDbContext db)
    {
        if (made) return;
        await db.Database.ExecuteSqlRawAsync(db.Database.IsSqlServer()
            ? "IF OBJECT_ID('dbo.UserLastUsed') IS NULL CREATE TABLE dbo.UserLastUsed (UserId nvarchar(450) NOT NULL PRIMARY KEY, LastUtc datetime2 NOT NULL)"
            : "CREATE TABLE IF NOT EXISTS UserLastUsed (UserId TEXT NOT NULL PRIMARY KEY, LastUtc TEXT NOT NULL)");
        made = true;
    }

    public record Row(string UserId, DateTime LastUtc);

    /// <summary>Every login's last-used time, by user id.</summary>
    public static async Task<Dictionary<string, DateTime>> AllAsync(AppDbContext db)
    {
        try
        {
            await EnsureAsync(db);
            return (await db.Database.SqlQueryRaw<Row>("SELECT UserId, LastUtc FROM UserLastUsed").ToListAsync())
                .ToDictionary(r => r.UserId, r => r.LastUtc);
        }
        catch { return []; }
    }
}
