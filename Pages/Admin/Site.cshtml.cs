using OreBrain.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace OreBrain.Pages.Admin;

/// <summary>Admin → Site settings: the facts the pages repeat (owner 2026-10-22), which map layers each view sees, and the Ore Brain map photo index (moved here from the
/// old one-page Admin, owner 2026-10-22).</summary>
public class SiteModel(IWebHostEnvironment env) : PageModel
{
    [TempData] public string? Flash { get; set; }

    public void OnGet() { }

    /// <summary>The facts the pages repeat (Services/SiteSettings): what the owner has set, and the values in use.</summary>
    public Dictionary<string, string> Saved => Services.SiteSettings.SavedText(env);
    public Services.SiteSettings.Values Facts => Services.SiteSettings.Get(env);

    public IActionResult OnPostFacts()
    {
        Services.SiteSettings.Save(env, Request.Form.ToDictionary(k => k.Key, k => (string?)k.Value.ToString()), User.Identity?.Name ?? "owner");
        Flash = "Site facts saved. The pages use them at once; the old values are kept in site_settings_history.jsonl.";
        return RedirectToPage(null, null, "facts");
    }

}
