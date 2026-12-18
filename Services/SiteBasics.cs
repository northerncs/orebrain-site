namespace OreBrain.Services;

/// <summary>Small helpers that lived in bigger kirklandgold.com services (Seo, PartnerOffers, PartnerApplications) and are all that
/// the kept parts need from them (copied 2026-12-18).</summary>
public static class Seo
{
    public static string BaseUrl(IConfiguration cfg) => (cfg["Site:BaseUrl"] ?? "https://orebrain.ca").TrimEnd('/');

    /// <summary>The address to put in links in emails and pages: this PC with its port, our own host, else Site:BaseUrl.</summary>
    public static string LinkBase(HttpContext ctx)
    {
        var cfg = ctx.RequestServices.GetRequiredService<IConfiguration>();
        var host = ctx.Request.Host.Host.ToLowerInvariant();
        var bare = host.StartsWith("www.") ? host[4..] : host;
        if (bare is "localhost" or "127.0.0.1" or "::1" or "[::1]") return $"{ctx.Request.Scheme}://{ctx.Request.Host}";
        var ours = bare is "orebrain.ca"
                   || (Uri.TryCreate(BaseUrl(cfg), UriKind.Absolute, out var b) && string.Equals(host, b.Host, StringComparison.OrdinalIgnoreCase));
        return ours ? "https://" + host : BaseUrl(cfg);
    }
}

public static class SiteTime
{
    static TimeZoneInfo? east;
    static TimeZoneInfo Eastern() => east ??= TimeZoneInfo.FindSystemTimeZoneById(OperatingSystem.IsWindows() ? "Eastern Standard Time" : "America/Toronto");
    public static DateTime ToEastern(DateTimeOffset t) => TimeZoneInfo.ConvertTime(t, Eastern()).DateTime;
    public static DateTime ToEastern(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Eastern());
}

public static class SiteMail
{
    /// <summary>Where site notices go (Smtp:To).</summary>
    public static string To(IConfiguration cfg) => cfg["Smtp:To"] ?? "info@orebrain.ca";
}
