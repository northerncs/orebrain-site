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
///  * Switched on only by "--DevOwner=true" on the command line (.claude/launch.json), never by an appsettings file.
///  * Development environment, started from the source project folder (a .csproj next to the content root: never a
///    published install or the server) and not under IIS / a hosting environment – otherwise startup fails.
///  * Per request: the connection is from loopback AND the Host is localhost / 127.0.0.1 (blocks DNS rebinding), and
///    only visitors who are not signed in are changed (a real sign-in keeps its own level).
/// </summary>
public static class DevOwner
{
    public static bool Configure(WebApplicationBuilder builder)
    {
        var args = Environment.GetCommandLineArgs();
        bool on = args.Any(a => a.Equals("--DevOwner=true", StringComparison.OrdinalIgnoreCase));
        if (!on) return false;
        bool projectFolder = Directory.EnumerateFiles(builder.Environment.ContentRootPath, "*.csproj").Any();
        bool hosted = Environment.GetEnvironmentVariable("APP_POOL_ID") is not null
                   || Environment.GetEnvironmentVariable("ASPNETCORE_IIS_PHYSICAL_PATH") is not null
                   || Environment.GetEnvironmentVariable("WEBSITE_SITE_NAME") is not null;
        if (!builder.Environment.IsDevelopment() || !projectFolder || hosted)
            throw new InvalidOperationException("--DevOwner is for development runs from the source project folder on this PC only.");
        Console.Error.WriteLine("warn: DevOwner on – requests from this PC (localhost) are the owner unless signed in.");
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
                         && (host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || host == "127.0.0.1");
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
            }
            await next();
        });
    }

    static async Task<ClaimsPrincipal> OwnerPrincipalAsync(IServiceProvider sp)
    {
        // the seeded admin, so pages that need a real user (planned holes, admin) work as when signed in
        var users = sp.GetRequiredService<UserManager<IdentityUser>>();
        // the Super user first (four levels, owner 2026-10-23), so this PC's own tools – deploy, sync, mailing – stay open
        var admin = (await users.GetUsersInRoleAsync(Seeder.SuperRole)).OrderBy(u => u.Email).FirstOrDefault()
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
