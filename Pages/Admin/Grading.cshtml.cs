using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using OreBrain.Data;
using OreBrain.Services;

namespace OreBrain.Pages.Admin;

/// <summary>Admin › Grading table (2026-12-20): the criteria and weights, and Ontario's metal showings ranked by them (Services/Grading.cs).</summary>
public class GradingModel(AppDbContext db, IWebHostEnvironment web) : PageModel
{
    [TempData] public string? Flash { get; set; }
    public Grading.Table Table { get; private set; } = new();
    public Dictionary<string, double> Standard { get; private set; } = [];
    public string? Saved { get; private set; }
    public Grading.Book? Book { get; private set; }

    public async Task OnGetAsync()
    {
        (Table, Saved) = Grading.Current(web);
        Standard = Grading.Defaults(web).Criteria.ToDictionary(c => c.Key, c => c.Weight);
        Book = await Grading.LoadAsync(web);
    }

    /// <summary>The ranked list. "w" carries weights being tried out (key:number, comma separated); they are not saved.</summary>
    public async Task<IActionResult> OnGetListAsync(string? family, string? land, string? q, string? w, int take = 50, string? by = null, string? sort = null, bool desc = false)
    {
        Response.Headers.CacheControl = "private, no-store";
        if (await Grading.LoadAsync(web) is not { } book) return new NoContentResult();
        var (t, _) = Grading.Current(web);
        foreach (var p in (w ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
            if (p.Split(':') is [var k, var n] && t.Criteria.FirstOrDefault(c => c.Key == k) is { } c && double.TryParse(n, NumberStyles.Float, CultureInfo.InvariantCulture, out var x) && x is >= 0 and <= 100) c.Weight = x;
        if (t.Criteria.Sum(c => c.Weight) <= 0) return BadRequest("At least one weight must be above 0.");
        return new JsonResult(Grading.List(book, t, family, land, q, Math.Clamp(take, 1, 500), by, sort, desc));
    }

    /// <summary>The look-back map data (as of Grading.LookYear) for the look-back page; read-only.</summary>
    public async Task<IActionResult> OnGetLookBackAsync()
    {
        Response.Headers.CacheControl = "private, no-store";
        if (await Grading.LoadAsync(web) is not { } book) return new NoContentResult();
        return new JsonResult(Grading.LookBack(book, Grading.Current(web).Table));
    }

    public IActionResult OnPostSave(Dictionary<string, string> weights)
    {
        var w = new Dictionary<string, double>();
        foreach (var (k, s) in weights) if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var x)) w[k] = x;
        Flash = Grading.Save(web, w, User.Identity?.Name ?? "owner") is { } wrong ? "Not saved: " + wrong : "Weights saved. Every save is kept in the history file.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostBuildAsync(CancellationToken ct)
    {
        try { Flash = await Grading.BuildAsync(db, web, ct); }
        catch (Exception ex) { Flash = "Not graded: " + ex.Message; }
        return RedirectToPage();
    }
}
