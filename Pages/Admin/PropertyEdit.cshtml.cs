using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using OreBrain.Data;
using OreBrain.Services;

namespace OreBrain.Pages.Admin;

/// <summary>Admin › Properties › Edit (2026-12-23, Graham: "Allow me to do a manual override for this for other properties"): set a property's name, company
/// (an MLAS holder or one typed in, like Kirkland Gold), operator and exact claim list; the outline is then those pieces. Rebuilds leave it (PropertyPacks.OverrideAsync).</summary>
public class PropertyEditModel(AppDbContext db) : PageModel
{
    [TempData] public string? Flash { get; set; }
    public OreProperty? P { get; private set; }
    public List<string> CompanyNames { get; private set; } = [];
    public List<string> OnMlas { get; private set; } = [];   // the pieces the outline is made of today, when the property came from a set or a claim list

    public async Task<IActionResult> OnGetAsync(int id)
    {
        P = await db.Properties.AsNoTracking().Include(p => p.Company).FirstOrDefaultAsync(p => p.Id == id);
        if (P is null) return NotFound();
        CompanyNames = await db.Companies.AsNoTracking().Where(c => c.Type != "number").OrderBy(c => c.Name).Select(c => c.Name).Distinct().ToListAsync();
        if (P.Claims is null && P.HighlightPropertyId is int hp)
            OnMlas = await db.HighlightClaims.AsNoTracking().Where(c => c.PropertyId == hp).OrderBy(c => c.Kind).ThenBy(c => c.Number)
                .Select(c => c.Kind == "claim" ? c.Number : c.Kind + " " + c.Number).ToListAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(int id, string name, string? company, string? op, string? claims, CancellationToken ct)
    {
        try { Flash = await PropertyPacks.OverrideAsync(db, id, name, company, op, claims, ct); }
        catch (Exception ex) { Flash = "Not saved: " + ex.Message; }
        return RedirectToPage(new { id });
    }
}
