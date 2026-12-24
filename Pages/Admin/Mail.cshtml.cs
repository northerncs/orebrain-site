using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using OreBrain.Services;

namespace OreBrain.Pages.Admin;

/// <summary>Admin › Mail: enter the SMTP password (stored encrypted, <see cref="MailSettings"/>) and send a test. Admins only (folder rule).</summary>
public class MailModel(IConfiguration cfg, EnquiryMail mail) : PageModel
{
    public string? Host => cfg["Smtp:Host"];
    public int Port => cfg.GetValue("Smtp:Port", 587);
    public string? Login => cfg["Smtp:User"];
    public string From => cfg["Smtp:From"] ?? "info@orebrain.ca";
    public string To => cfg["Smtp:To"] ?? "info@orebrain.ca";
    public bool FromConfig => !string.IsNullOrWhiteSpace(cfg["Smtp:Password"]);
    public bool Ready => mail.Configured;
    [TempData] public string? Note { get; set; }
    [TempData] public bool Ok { get; set; }

    public void OnGet() { }

    public async Task<IActionResult> OnPostSaveAsync(string? password, string? clear)
    {
        if (clear == "1") { await MailSettings.SetAsync(null, User.Identity?.Name); Note = "Password removed. No email goes out until a new one is saved."; Ok = true; }
        else if (string.IsNullOrWhiteSpace(password)) { Note = "Type the password first."; Ok = false; }
        else { await MailSettings.SetAsync(password.Trim(), User.Identity?.Name); Note = "Password saved (encrypted). Send a test to check it."; Ok = true; }
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostTestAsync(string to)
    {
        var (text, html) = new EmailLayout("Test · Admin › Mail", "Ore Brain can send email")
            { Why = "You got this because an Admin pressed Send test on orebrain.ca's Admin › Mail page." }
            .Text("If you can read this, the site's email works: free reports, lead notices and contact-form notices will go out.")
            .Build();
        var sent = await mail.SendTextAsync([to], "Ore Brain test email", text, html: html);
        Note = sent ? $"Test sent to {to}. Check that inbox (and its spam folder)." : "The test did not send: " + mail.LastError;
        Ok = sent;
        return RedirectToPage();
    }
}
