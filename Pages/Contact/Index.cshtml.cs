using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using OreBrain.Data;
using OreBrain.Services;

namespace OreBrain.Pages.Contact;

/// <summary>Contact / "Ask for a demo" (2026-12-18): saves an Enquiry (Admin › Enquiries is the record) and emails Smtp:To when mail is
/// set up. A hidden field catches simple bots; one post a minute per visitor.</summary>
public class IndexModel(AppDbContext db, EnquiryMail mail, IConfiguration cfg, ILogger<IndexModel> log) : PageModel
{
    public class Form
    {
        [Required(ErrorMessage = "Please add your name."), MaxLength(120)] public string Name { get; set; } = "";
        [MaxLength(160)] public string? Company { get; set; }
        [Required(ErrorMessage = "Please add your email."), EmailAddress(ErrorMessage = "That email doesn't look right."), MaxLength(256)] public string Email { get; set; } = "";
        [MaxLength(40)] public string? Phone { get; set; }
        [Required(ErrorMessage = "Please add a short message."), MaxLength(4000)] public string Message { get; set; } = "";
        public string? Website { get; set; }   // honeypot: people never see it
    }

    [BindProperty] public Form Input { get; set; } = new();
    public bool Sent { get; private set; }

    public void OnGet() { Sent = Request.Query.ContainsKey("sent"); }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!string.IsNullOrEmpty(Input.Website)) return RedirectToPage(new { sent = 1 });   // bot: pretend it worked
        if (!ModelState.IsValid) return Page();
        if (Request.Cookies.TryGetValue("ob_ct", out _)) { ModelState.AddModelError("", "Thanks - we already have a message from you. Please wait a minute before sending another."); return Page(); }
        var e = new Enquiry { Name = Input.Name.Trim(), Company = Input.Company?.Trim(), Email = Input.Email.Trim(), Phone = Input.Phone?.Trim(), Message = Input.Message.Trim() };
        db.Enquiries.Add(e);
        await db.SaveChangesAsync();
        Response.Cookies.Append("ob_ct", "1", new CookieOptions { MaxAge = TimeSpan.FromMinutes(1), HttpOnly = true, SameSite = SameSiteMode.Lax, Secure = Request.IsHttps });
        var to = (cfg["Smtp:To"] ?? "").Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var sent = await mail.SendTextAsync(to, $"Ore Brain enquiry from {e.Name}",
            $"Name: {e.Name}\nCompany: {e.Company}\nEmail: {e.Email}\nPhone: {e.Phone}\n\n{e.Message}\n\nAdmin › Enquiries has it too.", e.Email, e.Name);
        if (!sent) log.LogInformation("Enquiry {Id} saved; not emailed ({Why})", e.Id, mail.LastError);
        return RedirectToPage(new { sent = 1 });
    }
}
