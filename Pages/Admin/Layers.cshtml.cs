using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using OreBrain.Data;
using OreBrain.Services;

namespace OreBrain.Pages.Admin;

/// <summary>Admin › Public map layers (2026-12-18): the free Ontario Geological Survey layers under every set's map - where each came
/// from, when it was loaded, how many rows - and a button to load it again from the province's service.</summary>
public class LayersModel(AppDbContext db, IWebHostEnvironment web, IServiceScopeFactory scopes) : PageModel
{
    [TempData] public string? Flash { get; set; }
    public List<GeoSource> Sources { get; private set; } = [];

    public async Task OnGetAsync()
    {
        Sources = await db.GeoSources.AsNoTracking().ToListAsync();
        Run = await db.ProspectRuns.AsNoTracking().Where(r => r.Current).OrderByDescending(r => r.Id).FirstOrDefaultAsync();
        Runs = await db.ProspectRuns.AsNoTracking().OrderByDescending(r => r.Id).Take(6).ToListAsync();
        Target = await Targets.CurrentAsync(web);
        Deal = await db.DealRuns.AsNoTracking().Where(r => r.Current).OrderByDescending(r => r.Id).FirstOrDefaultAsync();
    }

    public ProspectRun? Run { get; private set; }

    public List<ProspectRun> Runs { get; private set; } = [];

    /// <summary>Starts a build in the background (the Abitibi takes several minutes); the page shows its progress. 2026-12-25: area choice and
    /// "put it on the map" tick; unticked = build only, preview on /map?heatrun=id, then "Make current".</summary>
    public IActionResult OnPostHeat(string area, bool current)
    {
        Flash = Prospect.Start(scopes, area ?? "kl", current) ? "Heat map build started in the background. Reload this page to see how far it has got."
            : "A heat map build is already running.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostHeatCurrentAsync(int id)
    {
        try { await Prospect.MakeCurrentAsync(db, id); Flash = $"Heat map run {id} is now on the map. Build the holder map, the targets list and the deal list again next."; }
        catch (Exception ex) { Flash = "Not changed: " + ex.Message; }
        return RedirectToPage();
    }

    public Targets.Book? Target { get; private set; }

    public async Task<IActionResult> OnPostTargetsAsync(CancellationToken ct)
    {
        try { Flash = await Targets.BuildAsync(db, web, ct); }
        catch (Exception ex) { Flash = "Targets list not built: " + ex.Message; }
        return RedirectToPage();
    }

    public DealRun? Deal { get; private set; }

    public async Task<IActionResult> OnPostDealsAsync(CancellationToken ct)
    {
        try { Flash = await Deals.BuildAsync(db, ct); }
        catch (Exception ex) { Flash = "Deal list not built: " + ex.Message; }
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostHoldersAsync([FromServices] IWebHostEnvironment env, CancellationToken ct)
    {
        try { Flash = await Holders.BuildAsync(db, env, ct); }
        catch (Exception ex) { Flash = "Holder map not built: " + ex.Message; }
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostClaimSearchAsync(CancellationToken ct)
    {
        try { Flash = await ClaimSearch.BuildAsync(db, ct); }
        catch (Exception ex) { Flash = "Claim search list not built: " + ex.Message; }
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostLoadAsync(string key, CancellationToken ct)
    {
        var keys = key == "all" ? PublicGeo.Layers.Select(l => l.Key).ToArray() : [key];
        var done = new List<string>();
        try
        {
            foreach (var k in keys.Where(k => PublicGeo.Layers.Any(l => l.Key == k)))
            {
                var t = DateTime.UtcNow;
                done.Add($"{await PublicGeo.LoadAsync(db, k, ct, HttpContext.RequestServices.GetRequiredService<IWebHostEnvironment>().ContentRootPath)} ({(DateTime.UtcNow - t).TotalSeconds:N0} s)");
            }
            Flash = "Loaded: " + string.Join("; ", done) + ".";
        }
        catch (Exception ex)
        {
            Flash = (done.Count > 0 ? "Loaded: " + string.Join("; ", done) + ". " : "") + "Stopped: " + ex.Message + " The layer that failed was left empty or as it was; try again later.";
        }
        return RedirectToPage();
    }
}
