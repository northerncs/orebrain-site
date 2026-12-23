using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using OreBrain.Data;
using OreBrain.Services;

namespace OreBrain.Pages.Admin;

/// <summary>Admin › Client sites (2026-12-23): per highlight set, whether its profile pages (/properties/{set}) are public, and the
/// client's own domains that open straight on it. Data: dbo.ClientSites (Services/ClientSites.cs).</summary>
public class ClientSitesModel(AppDbContext db) : PageModel
{
    [TempData] public string? Flash { get; set; }
    public List<(HighlightSet set, ClientSites.Site? site)> Rows { get; private set; } = [];

    public async Task OnGetAsync()
    {
        var sites = await ClientSites.AllAsync(db);
        Rows = (await db.HighlightSets.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Name).ToListAsync())
            .Select(s => (s, sites.FirstOrDefault(x => x.SetSlug == s.Slug))).ToList();
    }

    public async Task<IActionResult> OnPostAsync(string slug, bool published, bool has3d, string? hosts)
    {
        if (!await db.HighlightSets.AnyAsync(s => s.Slug == slug)) return NotFound();
        var clean = ClientSites.SplitHosts(hosts);
        var taken = (await ClientSites.AllAsync(db)).Where(s => s.SetSlug != slug).SelectMany(s => s.Hosts).Intersect(clean).ToList();
        if (taken.Count > 0) { Flash = "Not saved: " + string.Join(", ", taken) + " already belongs to another set."; return RedirectToPage(); }
        await ClientSites.SaveAsync(db, slug, published, hosts, has3d);
        Flash = $"Saved {slug}: {(published ? "public pages" : "sign-in only")}, {(has3d ? "with 3D" : "2D only")}, {clean.Length} domain{(clean.Length == 1 ? "" : "s")}.";
        return RedirectToPage();
    }
}
