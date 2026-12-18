using System.Net;
using System.Security.Claims;
using System.Threading.RateLimiting;
using OreBrain.Data;

namespace OreBrain.Services;

/// <summary>
/// Sign-in protection (security audit M4; owner 2026-10-22: "start the security items first (admin sign-in name, two-step
/// sign-in, sign-in rate limits)"), before the Owner-only archive goes to the server (Knowledge Base\82).
///  * Rate limit: every POST under /Account (sign-in, two-step code, set password) counts against the visitor's connection:
///    10 tries per 15 minutes, then "429 Too many attempts". Per-account lockout (5 wrong passwords, Program.cs) still applies.
///    The same limiter also caps POST /api/track and GET /api/geo/* per client IP (see Partition).
///  * Owners' two-step sign-in is optional (owner 2026-10-24: "can we make the two factor optional"): an Owner or Super user
///    turns it on at /Admin/Security, and from then on every sign-in asks for the code. With "Security:RequireOwnerTwoStep":
///    true (default false) it is required again: a signed-in Owner who did not sign in with a second step (claim amr = mfa)
///    can open only /Admin/Security (to set it up) and /Account/* until they do. DevOwner and local mode (this PC only, no
///    sign-in) are left alone. Partners are not asked for a second step.
/// Client IP (audit P1-auth-F3): behind Cloudflare every request comes from Cloudflare's address, so the visitor's own
/// address is read from "Site:ClientIpHeader" (default "CF-Connecting-IP") – but only when the connection itself comes
/// from Cloudflare's published ranges or a "Site:TrustedProxies" entry (CIDR list, optional). From any other peer the
/// header is ignored and the connection's address is used, so a visitor reaching the server directly can't make one up.
/// The host-firewall step in GO-LIVE.md is still worth doing.
/// </summary>
public static class SignInSecurity
{
    public const string MfaClaim = "amr", MfaValue = "mfa";

    /// <summary>True when Owners must sign in with two-step before Owner pages and data sync ("Security:RequireOwnerTwoStep").</summary>
    public static bool TwoStepRequired(IConfiguration cfg) => cfg.GetValue<bool>("Security:RequireOwnerTwoStep");

    /// <summary>Cloudflare's published ranges (cloudflare.com/ips-v4 and /ips-v6).</summary>
    static readonly System.Net.IPNetwork[] Cloudflare = new[]
    {
        "173.245.48.0/20", "103.21.244.0/22", "103.22.200.0/22", "103.31.4.0/22", "141.101.64.0/18", "108.162.192.0/18",
        "190.93.240.0/20", "188.114.96.0/20", "197.234.240.0/22", "198.41.128.0/17", "162.158.0.0/15", "104.16.0.0/13",
        "104.24.0.0/14", "172.64.0.0/13", "131.0.72.0/22",
        "2400:cb00::/32", "2606:4700::/32", "2803:f800::/32", "2405:b500::/32", "2405:8100::/32", "2a06:98c0::/29", "2c0f:f248::/32",
    }.Select(System.Net.IPNetwork.Parse).ToArray();

    /// <summary>True when the peer is Cloudflare or listed in "Site:TrustedProxies" (array or comma-separated CIDRs).</summary>
    /// <summary>True for Cloudflare's ranges and Site:TrustedProxies – an address that is a proxy, not a visitor (OwnerIps never learns one).</summary>
    public static bool IsProxy(IPAddress ip, IConfiguration cfg) => TrustedProxy(ip, cfg);

    static bool TrustedProxy(IPAddress peer, IConfiguration cfg)
    {
        if (Cloudflare.Any(n => n.Contains(peer))) return true;
        var sec = cfg.GetSection("Site:TrustedProxies");
        var list = sec.GetChildren().Select(c => c.Value).Append(sec.Value)
            .SelectMany(x => (x ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        foreach (var t in list)
            if (System.Net.IPNetwork.TryParse(t, out var n) ? n.Contains(peer)
                : IPAddress.TryParse(t, out var a) && (a.IsIPv4MappedToIPv6 ? a.MapToIPv4() : a).Equals(peer)) return true;
        return false;
    }

    public static string ClientIp(HttpContext ctx) => ClientIp(ctx, ctx.RequestServices.GetRequiredService<IConfiguration>());

    public static string ClientIp(HttpContext ctx, IConfiguration cfg)
    {
        var peer = ctx.Connection.RemoteIpAddress;
        if (peer is null) return "unknown";
        if (peer.IsIPv4MappedToIPv6) peer = peer.MapToIPv4();
        var h = cfg["Site:ClientIpHeader"] is { Length: > 0 } c ? c : "CF-Connecting-IP";
        if (TrustedProxy(peer, cfg) && ctx.Request.Headers[h].ToString() is { Length: > 0 } v
            && IPAddress.TryParse(v.Split(',')[0].Trim(), out var ip)) return ip.ToString();
        return peer.ToString();
    }

    public static void AddSignInRateLimit(this WebApplicationBuilder builder)
    {
        var cfg = builder.Configuration;
        builder.Services.AddRateLimiter(o =>
        {
            o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx => Partition(ctx, cfg));
            o.OnRejected = async (ctx, token) =>
            {
                var res = ctx.HttpContext.Response;
                var signin = ctx.HttpContext.Request.Path.StartsWithSegments("/Account");
                res.StatusCode = StatusCodes.Status429TooManyRequests;
                // logged so the owner can see whether real visitors hit a limit (Program's log / stdout)
                ctx.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("RateLimit")
                    .LogWarning("429 for {Ip} on {Method} {Path}", ClientIp(ctx.HttpContext, cfg), ctx.HttpContext.Request.Method, ctx.HttpContext.Request.Path);
                res.Headers.RetryAfter = signin ? "900" : "60";
                res.ContentType = "text/plain; charset=utf-8";
                await res.WriteAsync(signin ? "Too many sign-in attempts from your connection. Please try again in 15 minutes."
                    : "Too many requests", token);
            };
        });
    }

    /// <summary>Global limiter partitions: POST /Account 10 per 15 min (sign-in); POST /api/track 120 per minute and
    /// GET /api/geo/* 2000 per 5 min (sliding) (audit P4-partners-F5, P5a-geodata-F6; /map loads dozens of layers per view). All per
    /// ClientIp. UseRateLimiter runs before UseAuthentication, so roles can't exempt anyone; loopback visitors (Check-Map,
    /// DevOwner, local mode) are exempt from the two API limits.</summary>
    public static RateLimitPartition<string> Partition(HttpContext ctx, IConfiguration cfg)
    {
        var req = ctx.Request;
        if (HttpMethods.IsPost(req.Method) && req.Path.StartsWithSegments("/Account"))
            return RateLimitPartition.GetFixedWindowLimiter("signin:" + ClientIp(ctx, cfg), _ => new FixedWindowRateLimiterOptions
                { PermitLimit = 10, Window = TimeSpan.FromMinutes(15), QueueLimit = 0 });
        var track = HttpMethods.IsPost(req.Method) && req.Path.StartsWithSegments("/api/track");
        var geo = !track && HttpMethods.IsGet(req.Method) && req.Path.StartsWithSegments("/api/geo");
        if (!track && !geo) return RateLimitPartition.GetNoLimiter("-");
        var ip = ClientIp(ctx, cfg);
        if (IPAddress.TryParse(ip, out var a) && IPAddress.IsLoopback(a)) return RateLimitPartition.GetNoLimiter("-");
        return track
            ? RateLimitPartition.GetFixedWindowLimiter("track:" + ip, _ => new FixedWindowRateLimiterOptions
                { PermitLimit = 120, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 })
            // (raised from 600 per 5 min after review: /map/line asks ~14 geo strips per line, and several investors may share one office address)
            : RateLimitPartition.GetSlidingWindowLimiter("geo:" + ip, _ => new SlidingWindowRateLimiterOptions
                { PermitLimit = 2000, Window = TimeSpan.FromMinutes(5), SegmentsPerWindow = 5, QueueLimit = 0 });
    }

    /// <summary>After UseAuthentication and DevOwner, before UseAuthorization.</summary>
    public static void UseOwnerTwoStep(this WebApplication app)
    {
        if (!TwoStepRequired(app.Configuration)) return;   // optional (owner 2026-10-24); the sign-in still asks anyone who has it on
        app.Use(async (ctx, next) =>
        {
            var u = ctx.User;
            var path = ctx.Request.Path;
            if (u.Identity?.IsAuthenticated == true && u.IsInRole(Seeder.AdminRole) && !u.HasClaim("kg:dev", "1")
                && !u.HasClaim(MfaClaim, MfaValue)
                && !path.StartsWithSegments("/Admin/Security") && !path.StartsWithSegments("/Account"))
            {
                // pages go to the set-up page; data and file requests get a plain 403
                if (HttpMethods.IsGet(ctx.Request.Method) && ctx.Request.Headers.Accept.ToString().Contains("text/html"))
                    ctx.Response.Redirect("/Admin/Security?need=1");
                else
                    ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }
            await next();
        });
    }
}
