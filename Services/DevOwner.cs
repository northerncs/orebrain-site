using System.Net;
using System.Security.Claims;
using OreBrain.Data;
using Microsoft.AspNetCore.Identity;

namespace OreBrain.Services;

/// <summary>
/// DEV OWNER – a development run from the source folder treats requests from this PC as the owner (Owner view), so
/// Claude's browser pane can test the Owner view without a password. Nothing else of local mode comes with it
/// (no local files, no SQL master, no /local/* endpoints); the kg_view cookie still previews Partner / Public.
///
/// Safety, all of which must hold:
///  * Switched on by "--DevOwner=true" on the command line, or "DevAutoLogin": true in appsettings.Development.json (Graham
///    2026-12-19: "Can you add a localhost bypasss"). That file is read in Development only and never published.
///  * Development environment, started from the source project folder (a .csproj next to the content root: never a
///    published install or the server) and not under IIS / a hosting environment – otherwise the command line fails startup
///    and the setting is ignored.
///  * Per request: the connection is from loopback AND the Host is localhost / 127.0.0.1 (blocks DNS rebinding), nothing
///    came through a proxy or tunnel, and
///    only visitors who are not signed in are changed (a real sign-in keeps its own level).
/// The sign-in page itself is skipped too; /Account/Login?manual=1 still shows it.
/// </summary>
public static class DevOwner
{
    public static bool Configure(WebApplicationBuilder builder)
    {
        var args = Environment.GetCommandLineArgs();
        bool on = args.Any(a => a.Equals("--DevOwner=true", StringComparison.OrdinalIgnoreCase));
        bool setting = builder.Configuration.GetValue<bool>("DevAutoLogin");
        if (!on && !setting) return false;
        bool projectFolder = Directory.EnumerateFiles(builder.Environment.ContentRootPath, "*.csproj").Any();
        bool hosted = Environment.GetEnvironmentVariable("APP_POOL_ID") is not null
                   || Environment.GetEnvironmentVariable("ASPNETCORE_IIS_PHYSICAL_PATH") is not null
                   || Environment.GetEnvironmentVariable("WEBSITE_SITE_NAME") is not null;
        if (!builder.Environment.IsDevelopment() || !projectFolder || hosted)
        {
            if (!on) return false;
            throw new InvalidOperationException("--DevOwner is for development runs from the source project folder on this PC only.");
        }
        Console.Error.WriteLine("warn: DEV AUTO LOGIN IS ON – anyone on this PC opening localhost is the Super admin, no password. Development only.");
        return true;
    }

    /// <summary>After UseAuthentication, before UseAuthorization.</summary>
    public static void UseDevOwner(this WebApplication app, bool on)
    {
        if (!on) return;
        ClaimsPrincipal? owner = null;
        var picked = DateTime.MinValue;
        var gate = new SemaphoreSlim(1, 1);
        app.Use(async (ctx, next) =>
        {
            var host = ctx.Request.Host.Host;
            bool local = ctx.Connection.RemoteIpAddress is { } ip && IPAddress.IsLoopback(ip)
                         && (host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || host == "127.0.0.1")
                         && !ctx.Request.Headers.ContainsKey("X-Forwarded-For") && !ctx.Request.Headers.ContainsKey("CF-Connecting-IP");
            if (local && ctx.User.Identity?.IsAuthenticated != true)
            {
                // looked up again every 5 minutes, so a level change (four levels, Seeder.SuperRole) reaches a long-running 5080
                if (owner is null || DateTime.UtcNow - picked > TimeSpan.FromMinutes(5))
                {
                    await gate.WaitAsync();
                    try
                    {
                        if (owner is null || DateTime.UtcNow - picked > TimeSpan.FromMinutes(5))
                        {
                            owner = await OwnerPrincipalAsync(ctx.RequestServices);
                            picked = DateTime.UtcNow;
                        }
                    }
                    finally { gate.Release(); }
                }
                ctx.User = owner;
                if (HttpMethods.IsGet(ctx.Request.Method) && ctx.Request.Path.Equals("/Account/Login", StringComparison.OrdinalIgnoreCase)
                    && !ctx.Request.Query.ContainsKey("manual"))
                {
                    var back = ctx.Request.Query["ReturnUrl"].ToString();
                    bool ours = back.StartsWith('/') && !back.StartsWith("//") && !back.Contains('\\') && !back.Any(char.IsControl)
                                && !back.StartsWith("/Account", StringComparison.OrdinalIgnoreCase);
                    ctx.Response.Redirect(ours ? back : "/map");
                    return;
                }
            }
            await next();
        });
    }

    static async Task<ClaimsPrincipal> OwnerPrincipalAsync(IServiceProvider sp)
    {
        // the seeded admin, so pages that need a real user (planned holes, admin) work as when signed in
        var users = sp.GetRequiredService<UserManager<IdentityUser>>();
        // the Super user first (four levels, owner 2026-10-23), so this PC's own tools – deploy, sync, mailing – stay open
        var email = sp.GetRequiredService<IConfiguration>()["Seed:AdminEmail"] ?? "info@webdesignnorth.ca";
        var admin = (await users.GetUsersInRoleAsync(Seeder.SuperRole)).OrderByDescending(u => string.Equals(u.Email, email, StringComparison.OrdinalIgnoreCase)).ThenBy(u => u.Email).FirstOrDefault()
                    ?? (await users.GetUsersInRoleAsync(Seeder.AdminRole)).OrderBy(u => u.Email).FirstOrDefault();
        if (admin is not null)
        {
            var p = await sp.GetRequiredService<SignInManager<IdentityUser>>().CreateUserPrincipalAsync(admin);
            ((ClaimsIdentity)p.Identity!).AddClaim(new Claim("kg:dev", "1"));
            return p;
        }
        var id = new ClaimsIdentity([new(ClaimTypes.Name, "Owner (dev run)"), new(ClaimTypes.Role, Seeder.SuperRole), new(ClaimTypes.Role, Seeder.AdminRole),
                                     new(ClaimTypes.Role, Seeder.DataRoomRole), new("kg:dev", "1")], "DevOwner");
        return new ClaimsPrincipal(id);
    }
}
