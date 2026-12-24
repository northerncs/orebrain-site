using Microsoft.AspNetCore.Mvc.RazorPages;
using OreBrain.Services;

namespace OreBrain.Pages.Admin;

/// <summary>Admin › Grading results (2026-12-24): the ranked showings, map and filters, split off the Grading table page. The list comes from /Admin/Grading?handler=List with the saved weights.</summary>
public class GradingResultsModel(IWebHostEnvironment web) : PageModel
{
    public Grading.Book? Book { get; private set; }
    public async Task OnGetAsync() => Book = await Grading.LoadAsync(web);
}
