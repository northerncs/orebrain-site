using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using OreBrain.Data;
using OreBrain.Services;

namespace OreBrain.Pages.Admin;

/// <summary>Admin › Properties (2026-12-23, property packs stage 1, Knowledge Base\2026-12-23-property-packs-plan.md): the Company > Property > Block
/// list built from the holder map and the highlight sets, each property's pack counts and badge, and links to open it on the map and in 3D.</summary>
public class PropertiesModel(AppDbContext db, IWebHostEnvironment env) : PageModel
{
    [TempData] public string? Flash { get; set; }
    [BindProperty(SupportsGet = true)] public string? Q { get; set; }
    [BindProperty(SupportsGet = true)] public string? Detail { get; set; }
    [BindProperty(SupportsGet = true)] public string? Source { get; set; }
    public List<OreProperty> Rows { get; private set; } = [];
    public int Total { get; private set; }
    public int Companies { get; private set; }
    public Dictionary<string, int> Badges { get; private set; } = [];

    static readonly string[] Pilot = ["Eby-Otto", "Kirkland West"];

    public async Task OnGetAsync()
    {
        var q = db.Properties.AsNoTracking().Include(p => p.Company).AsQueryable();
        if (!string.IsNullOrWhiteSpace(Q)) { var w = Q.Trim(); q = q.Where(p => p.Name.Contains(w) || (p.Townships != null && p.Townships.Contains(w)) || (p.Company != null && p.Company.Name.Contains(w))); }
        if (Detail is "full" or "partial" or "map") q = q.Where(p => p.Detail == Detail);
        else if (Detail == "none") q = q.Where(p => p.Detail == null);
        if (Source is "holder" or "set") q = q.Where(p => p.Source == Source);
        Total = await q.CountAsync();
        Rows = await q.OrderByDescending(p => p.Source == "set").ThenByDescending(p => p.Ha).Take(200).ToListAsync();
        Companies = await db.Companies.CountAsync();
        Badges = await db.Properties.GroupBy(p => p.Detail ?? "not packed").Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
    }

    public async Task<IActionResult> OnPostBuildAsync(CancellationToken ct)
    {
        try { Flash = "Built: " + await PropertyPacks.BuildAsync(db, env, ct); }
        catch (Exception ex) { Flash = "Build failed: " + ex.Message; }
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostPackAsync(int? id, string? which, CancellationToken ct)
    {
        var t0 = DateTime.UtcNow;
        var ids = id is int one ? [one]
            : which == "pilot" ? await db.Properties.Where(p => Pilot.Contains(p.Name)).Select(p => p.Id).ToListAsync(ct)
            : await db.Properties.Where(p => p.PackUtc == null).OrderByDescending(p => p.Source == "set").ThenByDescending(p => p.Ha).Select(p => p.Id).Take(100).ToListAsync(ct);
        foreach (var i in ids) await PropertyPacks.PackAsync(db, i, ct);
        Flash = $"Packed {ids.Count} propert{(ids.Count == 1 ? "y" : "ies")} in {(DateTime.UtcNow - t0).TotalSeconds:N0} s.";
        return RedirectToPage(new { Q, Detail, Source });
    }
}
