using OreBrain.Data;
using Microsoft.EntityFrameworkCore;

namespace OreBrain.Services;

/// <summary>What needs the owner, for the admin portal's side menu badges and the Home tiles (owner 2026-10-22: "We need a basic
/// admin portal"). Counted once per request: the admin layout and the Home page share the result through HttpContext.Items.
/// The master (eby) queues (documents waiting for approval, geology) are counted on /Admin/ToApprove, in local mode only.</summary>
public static class AdminCounts
{
    /// <param name="FilesToReview">null = the file inventory couldn't be read</param>
    /// <param name="NewRequests">users' questions and feature requests still marked New (Admin → Requests)</param>
    /// <param name="NewOffers">partners with an offer version the owners haven't opened yet (Admin → Offers)</param>
    /// <param name="Interested">"very interested" people and anonymous visitors (30 min on the site in all) active in the last 7 days (Admin → Partners)</param>
    /// <param name="ChatUnread">conversations with messages this Admin hasn't read (Admin › Chat, Services/Chat.cs)</param>
    /// <param name="NewNotes">investors' /map notes still open with no owners' reply (Services/MapNotes.cs; the list opens with /map?notes=open)</param>
    public record Counts(int Applications, DateTime? OldestApplicationUtc, int Enquiries, int? FilesToReview, int Expiring, int NewOffers = 0, int NewRequests = 0,
                         int Interested = 0, int NewNotes = 0, int ChatUnread = 0);

    const string Key = "OB.AdminCounts";

    public static async Task<Counts> GetAsync(HttpContext http, AppDbContext db)
    {
        if (http.Items[Key] is Counts c) return c;
        var enquiries = await db.Enquiries.CountAsync(e => !e.Handled);
        int? files = null;   // TODO: per-set document store review queue
        var now = DateTime.UtcNow;
        var soon = now.AddDays(30);
        var expiring = await db.Partners.CountAsync(p => p.ExpiresUtc != null && p.ExpiresUtc > now && p.ExpiresUtc < soon);
        var requests = await UserRequests.NewCountAsync(db);
        var interested = await PartnerTracking.InterestedCountAsync(db, PartnerTracking.Threshold(http.RequestServices.GetRequiredService<IConfiguration>()), now.AddDays(-7));
        // (applications, offers, map notes and chat were left out of Ore Brain 2026-12-18: always 0)
        c = new(0, null, enquiries, files, expiring, 0, requests, interested, 0, 0);
        http.Items[Key] = c;
        return c;
    }

    /// <summary>"3 h", "2 days" – how long the oldest application has waited.</summary>
    public static string Waited(DateTime utc)
    {
        var t = DateTime.UtcNow - utc;
        return t.TotalHours < 1 ? "under an hour" : t.TotalHours < 48 ? $"{(int)t.TotalHours} h" : $"{(int)t.TotalDays} days";
    }
}
