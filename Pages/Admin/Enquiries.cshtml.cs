using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using OreBrain.Data;

namespace OreBrain.Pages.Admin;

/// <summary>Admin › Enquiries (2026-12-18): the contact form's messages, newest first; mark one handled.</summary>
public class EnquiriesModel(AppDbContext db) : PageModel
{
    public List<Enquiry> Rows { get; private set; } = [];
    public async Task OnGetAsync() => Rows = await db.Enquiries.AsNoTracking().OrderBy(e => e.Handled).ThenByDescending(e => e.UtcTime).Take(300).ToListAsync();
    public async Task<IActionResult> OnPostHandledAsync(int id, bool handled)
    {
        await db.Enquiries.Where(e => e.Id == id).ExecuteUpdateAsync(u => u.SetProperty(e => e.Handled, handled));
        return RedirectToPage();
    }
}
