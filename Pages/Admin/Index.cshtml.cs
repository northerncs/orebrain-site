using OreBrain.Data;
using OreBrain.Services;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace OreBrain.Pages.Admin;

/// <summary>Admin → Home: "Needs attention" tiles and a short recent-activity list (owner 2026-10-22, mock-up approved). The old
/// one-page sections moved to People, Inbox, Site settings and Activity; old /Admin#… links are forwarded by the page's script.</summary>
public class IndexModel(AppDbContext db) : PageModel
{
    /// <summary>One row: who (email or name, linked to their activity), then what – a link to the thing itself (owner 2026-11-20:
    /// "email and opened in two columns", the word "opened" replaced by the link).</summary>
    public record Item(DateTime Utc, string? Who, string? WhoHref, string Text, string? Href, bool NewTab = false);

    public AdminCounts.Counts Counts { get; private set; } = null!;
    public bool Local => false;
    public List<Item> Recent { get; } = [];

    public async Task OnGetAsync()
    {
        Counts = await AdminCounts.GetAsync(HttpContext, db);
        foreach (var e in await db.Enquiries.OrderByDescending(e => e.UtcTime).Take(4).ToListAsync())
        {
            var href = "/Admin/Inbox" + (e.Handled ? "?show=all" : "");
            Recent.Add(new(e.UtcTime, e.Name, href, "Enquiry" + (e.Handled ? " (handled)" : ""), href));
        }
        foreach (var l in await db.AccessLogs.OrderByDescending(l => l.UtcTime).Take(6).ToListAsync())
        {
            var (kind, label, href, _) = ActivityModel.Describe(l.Path ?? "");
            var who = l.UserName is null ? null : "/Admin/Activity?who=" + Uri.EscapeDataString(l.UserName);
            var text = kind switch { "sign-in" => "signed in", "failed" => "failed sign-in", "file" => l.Path ?? "", _ => label };
            Recent.Add(new(l.UtcTime, l.UserName, who, text, href ?? who ?? "/Admin/Activity", href is not null && kind is "file" or "map"));
        }
        Recent.Sort((x, y) => y.Utc.CompareTo(x.Utc));
        if (Recent.Count > 8) Recent.RemoveRange(8, Recent.Count - 8);
    }
}
