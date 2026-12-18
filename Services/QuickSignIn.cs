using System.Security.Cryptography;
using System.Text;
using OreBrain.Data;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;

namespace OreBrain.Services;

/// <summary>
/// Easy, safe-enough sign-in for investors (owner 2026-10-24: "We want security but not for nox. We dont want to miss out on an
/// investor because of red tape. We do need to record IP and every login."):
///  * <see cref="NewPassword"/> – a 10-character password that is easy to read from an email (no 0/O, 1/l/I look-alikes);
///  * <see cref="LinkAsync"/> – the welcome email's one-click link: it signs the person straight in, works once, and ends after
///    <see cref="LinkDays"/> days. After that they sign in with their email and password. Owners (Admin) and anyone with two-step
///    never get one. The link's hash and end date live in AspNetUserTokens (no new table); a new link replaces the old one;
///  * a timed-out link (owner 2026-11-04: "increase the investor link time out to 14 days … if they are timed out have a button to
///    request new login … log that the email timed out and they clicked it again. Allow this for up to 1 month then … send admin a
///    request"): for <see cref="RenewDays"/> days after it ends, /Account/Welcome offers "Email me a new link" (<see cref="RenewAsync"/>,
///    a fresh <see cref="LinkDays"/>-day link to the login's own address; the month is not extended by it). After that it offers
///    "Link timed out – request a new login", which becomes an Admin › Requests ticket (<see cref="AskedAsync"/> stops repeats).
///    Every timed-out click, new link and request is a line in AccessLogs;
///  * <see cref="Remember"/> – "keep me signed in on this computer": investors 30 days, owners 7, renewed while they use the site;
///  * <see cref="LogAsync"/> – every sign-in and failed sign-in in AccessLogs (Admin › Activity) with the visitor's IP (the real one
///    behind Cloudflare via Site:ClientIpHeader, <see cref="SignInSecurity.ClientIp"/>) and their browser and system.
/// </summary>
public static class QuickSignIn
{
    /// <summary>How long a one-click link works (owner 2026-11-04: 14 days; was 30).</summary>
    public const int LinkDays = 14;
    /// <summary>How long after a link times out the person may email themselves a new one; after that, an admin request.</summary>
    public const int RenewDays = 30;
    const string Provider = "KG", TokenName = "QuickSignIn";
    const string Upper = "ABCDEFGHJKLMNPQRSTUVWXYZ", Lower = "abcdefghijkmnpqrstuvwxyz", Digits = "23456789";

    /// <summary>10 characters like "Kx7m-Rp4Tq": an upper, a lower and a digit at least, one dash (the site's rules ask for a symbol).</summary>
    public static string NewPassword()
    {
        var all = Upper + Lower + Digits;
        var c = new char[9];
        c[0] = Upper[RandomNumberGenerator.GetInt32(Upper.Length)];
        c[1] = Lower[RandomNumberGenerator.GetInt32(Lower.Length)];
        c[2] = Digits[RandomNumberGenerator.GetInt32(Digits.Length)];
        for (var i = 3; i < c.Length; i++) c[i] = all[RandomNumberGenerator.GetInt32(all.Length)];
        RandomNumberGenerator.Shuffle(c.AsSpan());
        return new string(c, 0, 4) + "-" + new string(c, 4, 5);
    }

    /// <summary>A one-click sign-in link for this login, or null for owners and two-step logins (they always sign in properly).</summary>
    public static async Task<string?> LinkAsync(UserManager<IdentityUser> users, IdentityUser u, string site)
    {
        if (u.TwoFactorEnabled || await users.IsInRoleAsync(u, Seeder.AdminRole)) return null;
        var ends = DateTime.UtcNow.AddDays(LinkDays);
        return await SaveLinkAsync(users, u, site, ends, ends.AddDays(RenewDays));
    }

    // saved as "hash|ends|renewUntil|asked" (links made before 2026-11-04: "hash|ends", renewable for RenewDays after they end)
    static async Task<string> SaveLinkAsync(UserManager<IdentityUser> users, IdentityUser u, string site, DateTime ends, DateTime renewUntil, bool asked = false)
    {
        var t = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(24));
        await users.SetAuthenticationTokenAsync(u, Provider, TokenName, $"{Hash(t)}|{ends.Ticks}|{renewUntil.Ticks}|{(asked ? 1 : 0)}");
        return $"{site.TrimEnd('/')}/Account/Welcome?uid={Uri.EscapeDataString(u.Id)}&t={t}";
    }

    sealed record Saved(DateTime Ends, DateTime RenewUntil, bool Asked);

    /// <summary>The saved link for this login when <paramref name="t"/> is it, else null.</summary>
    static async Task<(IdentityUser U, Saved S)?> FindAsync(UserManager<IdentityUser> users, string? uid, string? t)
    {
        if (string.IsNullOrEmpty(uid) || string.IsNullOrEmpty(t) || t.Length > 100 || await users.FindByIdAsync(uid) is not { } u) return null;
        var parts = (await users.GetAuthenticationTokenAsync(u, Provider, TokenName))?.Split('|');
        if (parts is not { Length: >= 2 } || !long.TryParse(parts[1], out var ends)
            || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(parts[0]), Encoding.ASCII.GetBytes(Hash(t)))) return null;
        var end = new DateTime(ends, DateTimeKind.Utc);
        var renew = parts.Length >= 3 && long.TryParse(parts[2], out var r) ? new DateTime(r, DateTimeKind.Utc) : end.AddDays(RenewDays);
        return (u, new Saved(end, renew, parts.Length >= 4 && parts[3] == "1"));
    }

    /// <summary>Why a timed-out link can't sign in: "ended" (may email itself a new one), "lapsed" (over <see cref="RenewDays"/> days
    /// past its end: request a new login), "asked" (that request was sent already).</summary>
    static string Ended(Saved s) => s.Asked ? "asked" : DateTime.UtcNow < s.RenewUntil ? "ended" : "lapsed";

    /// <summary>Checks and uses up a link: the login, or why not ("used" – also an unknown link – or see <see cref="Ended"/>). A
    /// timed-out link is kept, so each later click lands on the same "timed out" page and can ask for a new one.</summary>
    public static async Task<(IdentityUser? User, string? Why)> UseAsync(UserManager<IdentityUser> users, string? uid, string? t)
    {
        if (await FindAsync(users, uid, t) is not var (u, s)) return (null, "used");
        if (s.Ends < DateTime.UtcNow) return (null, Ended(s));
        await users.RemoveAuthenticationTokenAsync(u, Provider, TokenName);   // works once
        if (u.TwoFactorEnabled || await users.IsInRoleAsync(u, Seeder.AdminRole) || await users.IsLockedOutAsync(u)) return (null, "used");
        return (u, null);
    }

    /// <summary>"Email me a new link": a timed-out link still inside its month gets a fresh one (the old one stops working), or why not.</summary>
    public static async Task<(IdentityUser? User, string? Url, string? Why)> RenewAsync(UserManager<IdentityUser> users, string? uid, string? t, string site)
    {
        if (await FindAsync(users, uid, t) is not var (u, s)) return (null, null, "used");
        if (s.Ends >= DateTime.UtcNow) return (null, null, "link");
        if (Ended(s) != "ended") return (null, null, Ended(s));
        if (u.TwoFactorEnabled || await users.IsInRoleAsync(u, Seeder.AdminRole)) return (null, null, "used");
        if (await users.IsLockedOutAsync(u) || string.IsNullOrEmpty(u.Email)) return (null, null, "locked");   // (sign-in turned off: ask us)
        return (u, await SaveLinkAsync(users, u, site, DateTime.UtcNow.AddDays(LinkDays), s.RenewUntil), null);
    }

    /// <summary>"Link timed out – request a new login": the login when this lapsed link may still send its one request (marks it sent).</summary>
    public static async Task<(IdentityUser? User, string? Why)> AskedAsync(UserManager<IdentityUser> users, string? uid, string? t)
    {
        if (await FindAsync(users, uid, t) is not var (u, s)) return (null, "used");
        if (s.Ends >= DateTime.UtcNow) return (null, "link");
        if (s.Asked) return (null, "asked");   // (one request per link; also allowed inside the month when data-room access has ended)
        var hash = (await users.GetAuthenticationTokenAsync(u, Provider, TokenName))!.Split('|')[0];
        await users.SetAuthenticationTokenAsync(u, Provider, TokenName, $"{hash}|{s.Ends.Ticks}|{s.RenewUntil.Ticks}|1");
        return (u, null);
    }

    /// <summary>The "here's your new link" email (EmailLayout, like every site email).</summary>
    public static (string Text, string Html) NewLinkEmail(string email, string url, string site, SiteSettings.Values contact)
    {
        var login = $"{site.TrimEnd('/')}/Account/Login";
        return new EmailLayout("Ore Brain", "Your new sign-in link")
            {
                Badge = "Investor access",
                Preheader = "Here's the new one-click link you asked for.",
                Why = "You got this because someone asked for a new sign-in link for this address on orebrain.ca. Didn't ask? You can ignore it.",
            }
            .Text("You asked for a new sign-in link. Click the button and you're in.")
            .Button(url, "Open the Ore Brain map", $"The button signs you in once and works for {LinkDays} days. After that, sign in with your email and password.")
            .Rows(new EmailRow("Sign in with", email), new("Sign in later at", login, login), new("Questions", contact.Email, "mailto:" + contact.Email))
            .Text("The button is just for you – please don't forward this email.")
            .Build();
    }

    static string Hash(string t) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(t)));

    /// <summary>The sign-in cookie for "keep me signed in on this computer".</summary>
    public static AuthenticationProperties Remember(bool owner) =>
        new() { IsPersistent = true, AllowRefresh = true, ExpiresUtc = DateTimeOffset.UtcNow.AddDays(owner ? 7 : 30) };

    /// <summary>One AccessLogs row: <paramref name="what"/> is "sign-in…" (counted as signed in by Admin › Mailing) or "failed sign-in…".</summary>
    public static async Task LogAsync(AppDbContext db, HttpContext http, string? userName, string what)
    {
        var cfg = http.RequestServices.GetRequiredService<IConfiguration>();
        var path = $"({what}) {Device(http.Request.Headers.UserAgent.ToString())}";
        var ip = SignInSecurity.ClientIp(http, cfg);
        db.AccessLogs.Add(new AccessLog
        {
            UserName = userName is { Length: > 256 } ? userName[..256] : userName,
            Path = path.Length > 400 ? path[..400] : path,
            Ip = ip.Length > 64 ? ip[..64] : ip,
        });
        await db.SaveChangesAsync();
    }

    /// <summary>Where a sign-in lands when it wasn't sent from a page (owner 2026-11-02: "After login go to the map 3d with the intro
    /// video … after password creation as well … only first time for each"): /map in 3D, with the first-visit card (?welcome=1, its
    /// 90-second tour) on that login's first sign-in only – also when the sign-in came from /map (<paramref name="returnUrl"/>).
    /// Call after <see cref="LogAsync"/> has logged this one. <paramref name="returnUrl"/> must already be checked as local.</summary>
    public static async Task<string> MapHomeAsync(AppDbContext db, string? userName, string? returnUrl = null)
    {
        var first = await db.AccessLogs.CountAsync(a => a.UserName == userName && a.Path.StartsWith("(sign-in")) <= 1;
        if (string.IsNullOrEmpty(returnUrl)) return first ? "/map?v=3d&welcome=1" : "/map?v=3d";
        var toMap = returnUrl.Equals("/map", StringComparison.OrdinalIgnoreCase) || returnUrl.StartsWith("/map?", StringComparison.OrdinalIgnoreCase);
        return first && toMap && !returnUrl.Contains("welcome=") ? returnUrl + (returnUrl.Contains('?') ? "&" : "?") + "welcome=1" : returnUrl;
    }

    /// <summary>"Chrome on Windows", "Safari on iPhone", … – enough to tell someone's computers apart on Admin › Activity.</summary>
    public static string Device(string ua)
    {
        if (string.IsNullOrWhiteSpace(ua)) return "unknown browser";
        string os = ua.Contains("iPhone") ? "iPhone" : ua.Contains("iPad") ? "iPad" : ua.Contains("Android") ? "Android"
                  : ua.Contains("Windows") ? "Windows" : ua.Contains("Mac OS X") ? "Mac" : ua.Contains("CrOS") ? "Chromebook"
                  : ua.Contains("Linux") ? "Linux" : "other system";
        string br = ua.Contains("Edg/") ? "Edge" : ua.Contains("OPR/") ? "Opera" : ua.Contains("Firefox/") || ua.Contains("FxiOS") ? "Firefox"
                  : ua.Contains("CriOS") || ua.Contains("Chrome/") ? "Chrome" : ua.Contains("Safari/") ? "Safari" : "browser";
        return $"{br} on {os}";
    }
}
