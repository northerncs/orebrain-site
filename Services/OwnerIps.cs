using System.Net;
using OreBrain.Data;
using Microsoft.EntityFrameworkCore;

namespace OreBrain.Services;

/// <summary>Our own internet connections (owner 2026-11-21: "can login record IP? Recognize the IPs for Graham, David and Doug" –
/// "flag those actions as testing"). Learnt from the sign-ins of the logins named in <c>Access:Names</c> (appsettings.json, email →
/// name) over the last <see cref="Days"/> days, from AccessLogs, which already records every sign-in's IP. An IPv4 address counts as
/// it is; IPv6 by its /64 network (phones and PCs change the last half of the address every day). Cloudflare's and local addresses
/// are never learnt – before 2026-11-05 every visitor's IP was recorded as Cloudflare's.
/// Used by Admin › Activity (an IP from one of these networks reads "Graham · testing") and by partner tracking: a visit from one is
/// saved with Source "testing:&lt;name&gt;" and left out of the partner counts (<see cref="PartnerTracking.VisitsAsync"/>).
/// No new table; nothing about visitors is stored beyond what was already there.</summary>
public static class OwnerIps
{
    const int Days = 120;
    static readonly TimeSpan Fresh = TimeSpan.FromMinutes(10);
    static (DateTime At, Dictionary<string, string> Map) cache = (DateTime.MinValue, new());
    static readonly SemaphoreSlim gate = new(1, 1);

    /// <summary>The key an address is matched by: IPv4 as it is, IPv6 its /64 network; null for no address.</summary>
    public static string? Key(string? ip)
    {
        if (string.IsNullOrWhiteSpace(ip) || !IPAddress.TryParse(ip.Trim(), out var a)) return null;
        if (a.IsIPv4MappedToIPv6) a = a.MapToIPv4();
        if (a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6)
        { var b = a.GetAddressBytes(); return string.Join(":", Enumerable.Range(0, 4).Select(i => ((b[i * 2] << 8) | b[i * 2 + 1]).ToString("x"))) + "::/64"; }
        return a.ToString();
    }

    static bool Learnable(string ip, IConfiguration cfg)
    {
        if (!IPAddress.TryParse(ip, out var a)) return false;
        if (a.IsIPv4MappedToIPv6) a = a.MapToIPv4();
        if (IPAddress.IsLoopback(a) || a.IsIPv6LinkLocal || a.IsIPv6SiteLocal) return false;
        var b = a.GetAddressBytes();
        if (a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && (b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168))) return false;
        return !SignInSecurity.IsProxy(a, cfg);
    }

    /// <summary>Network key → name ("Graham", "David", "Doug Robinson"), from the last <see cref="Days"/> days of their sign-ins.</summary>
    public static async Task<Dictionary<string, string>> MapAsync(AppDbContext db, IConfiguration cfg)
    {
        if (DateTime.UtcNow - cache.At < Fresh) return cache.Map;
        await gate.WaitAsync();
        try
        {
            if (DateTime.UtcNow - cache.At < Fresh) return cache.Map;
            var names = cfg.GetSection("Access:Names").GetChildren().Where(c => !string.IsNullOrWhiteSpace(c.Value))
                .ToDictionary(c => c.Key.Trim().ToLowerInvariant(), c => c.Value!.Trim());
            var map = new Dictionary<string, string>();
            if (names.Count > 0)
            {
                var since = DateTime.UtcNow.AddDays(-Days);
                var keys = names.Keys.ToList();
                var rows = await db.AccessLogs.AsNoTracking()
                    .Where(a => a.UtcTime >= since && a.Ip != null && a.UserName != null && a.Path.StartsWith("(sign-in") && keys.Contains(a.UserName.ToLower()))
                    .OrderBy(a => a.UtcTime).Select(a => new { a.UserName, a.Ip }).ToListAsync();
                foreach (var r in rows)
                    if (Learnable(r.Ip!, cfg) && Key(r.Ip) is { } k) map[k] = names[r.UserName!.ToLowerInvariant()];   // (newest sign-in wins a shared network)
            }
            cache = (DateTime.UtcNow, map);
            return map;
        }
        catch { return cache.Map; }
        finally { gate.Release(); }
    }

    /// <summary>Whose network this address is on, or null.</summary>
    public static string? Who(IReadOnlyDictionary<string, string> map, string? ip) => Key(ip) is { } k && map.TryGetValue(k, out var n) ? n : null;

    /// <summary>Whose network this request comes from (the real visitor address behind Cloudflare), or null.</summary>
    public static async Task<string?> WhoAsync(HttpContext http)
    {
        try
        {
            var cfg = http.RequestServices.GetRequiredService<IConfiguration>();
            var db = http.RequestServices.GetRequiredService<AppDbContext>();
            return Who(await MapAsync(db, cfg), SignInSecurity.ClientIp(http, cfg));
        }
        catch { return null; }
    }
}
