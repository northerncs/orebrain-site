using System.ComponentModel.DataAnnotations;
using OreBrain.Data;
using OreBrain.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace OreBrain.Pages.Account;

/// <summary>The welcome email's one-click link (owner 2026-10-24: "they click the email and it goes right in … Once the person clicks the
/// link the first time they have to enter the password next time. Have a pop up do you want to change your password or keep what you
/// have. Allow them to bypass."). Opening the link changes nothing (mail scanners open links); the page posts itself at once, which
/// uses the link up (Services/QuickSignIn.cs), signs the person in and remembers this computer for 30 days. Then: keep the password
/// from the email, or choose their own – and "Install the app".</summary>
public class WelcomeModel(UserManager<IdentityUser> users, SignInManager<IdentityUser> signIn, AppDbContext db, EnquiryMail mail,
    IConfiguration cfg, IWebHostEnvironment env) : PageModel
{
    [BindProperty(SupportsGet = true)] public string? Uid { get; set; }
    [BindProperty(SupportsGet = true)] public string? T { get; set; }
    [BindProperty, MinLength(PasswordRules.MinLength, ErrorMessage = "That password is too short."), DataType(DataType.Password)] public string? Password { get; set; }
    [BindProperty, Compare(nameof(Password), ErrorMessage = "The two passwords don't match."), DataType(DataType.Password)] public string? Confirm { get; set; }

    /// <summary>"link" (about to go in), "in" (signed in: keep or change the password), "saved", "used", "ended" (timed out: email
    /// me a new link), "lapsed" (over a month past: request a new login), "asked" (that request is in), "renewed" (new link emailed).</summary>
    public string State { get; private set; } = "link";
    public string? Error { get; private set; }
    /// <summary>Where the new link went ("a•••@example.com") or the request number – for the "renewed" / "asked" messages.</summary>
    public string? Sent { get; private set; }
    /// <summary>"Open the Ore Brain map": 3D, with the intro card on this login's first sign-in (QuickSignIn.MapHomeAsync).</summary>
    public string MapUrl { get; private set; } = "/map?v=3d";

    public IActionResult OnGet() => Uid is null || T is null ? Redirect("/Account/Login") : Page();

    public async Task<IActionResult> OnPostAsync()
    {
        var (u, why) = await QuickSignIn.UseAsync(users, Uid, T);
        if (u is null)
        {
            State = why!;
            await QuickSignIn.LogAsync(db, HttpContext, (await users.FindByIdAsync(Uid ?? ""))?.UserName,
                why == "used" ? "failed sign-in, email link used" : $"failed sign-in, email link timed out, clicked again ({Words(why)})");
            return Page();
        }
        if (await db.Partners.FindAsync(u.Id) is { ExpiresUtc: { } exp } && exp < DateTime.UtcNow)
        {
            State = "ended"; Error = "Your data-room access has ended. Contact us to renew it.";
            return Page();
        }
        await signIn.SignInAsync(u, QuickSignIn.Remember(owner: false));
        await QuickSignIn.LogAsync(db, HttpContext, u.UserName, "sign-in, email link");
        await PartnerTracking.RecordAsync(db, u.Email ?? u.UserName, "email_link");
        MapUrl = await QuickSignIn.MapHomeAsync(db, u.UserName);
        State = "in";
        return Page();
    }

    /// <summary>"Choose my own password" – the person is signed in from the link a moment ago.</summary>
    public async Task<IActionResult> OnPostPasswordAsync()
    {
        if (await users.GetUserAsync(User) is not { } u || await users.IsInRoleAsync(u, Seeder.AdminRole)) return Redirect("/Account/Login");
        State = "in";
        if (string.IsNullOrEmpty(Password)) { Error = "Type your new password twice, or keep the one from the email."; return Page(); }
        if (!ModelState.IsValid) return Page();
        var res = await users.ResetPasswordAsync(u, await users.GeneratePasswordResetTokenAsync(u), Password);
        if (!res.Succeeded) { Error = string.Join(" ", res.Errors.Select(e => e.Description)); return Page(); }
        await signIn.SignInAsync(u, QuickSignIn.Remember(owner: false));   // a new password signs out other computers; keep this one
        MapUrl = await QuickSignIn.MapHomeAsync(db, u.UserName);           // (before this sign-in's row: the email link's one is the first)
        await QuickSignIn.LogAsync(db, HttpContext, u.UserName, "sign-in, own password chosen");
        await PartnerTracking.RecordAsync(db, u.Email ?? u.UserName, "password_set");
        State = "saved";
        return Page();
    }

    static string Words(string? why) => why switch
    {
        "ended" => "can email a new link", "lapsed" => "over a month, can request a new login", "asked" => "new login already requested", _ => why ?? "",
    };

    /// <summary>"Email me a new link" – a timed-out link inside its month (Services/QuickSignIn.cs RenewAsync). The new link goes to
    /// the login's own address only, never onto this page.</summary>
    public async Task<IActionResult> OnPostRenewAsync()
    {
        var site = Seo.LinkBase(HttpContext);
        var (u, url, why) = await QuickSignIn.RenewAsync(users, Uid, T, site);
        if (why == "locked") { State = "lapsed"; Error = "We can't send a new link to this login. Ask us for a new login below."; return Page(); }
        if (u is null) { State = why!; return Page(); }
        if (await db.Partners.FindAsync(u.Id) is { ExpiresUtc: { } exp } && exp < DateTime.UtcNow)
        {
            State = "lapsed"; Error = "Your data-room access has ended, so we can't send a new link. Ask us for a new login below.";
            await QuickSignIn.LogAsync(db, HttpContext, u.UserName, "email link timed out, new link refused (data-room access ended)");
            return Page();
        }
        var (text, html) = QuickSignIn.NewLinkEmail(u.Email!, url!, site, SiteSettings.Now);
        if (await mail.SendTextAsync([u.Email!], "Your new sign-in link – Ore Brain", text, html: html))
        {
            await QuickSignIn.LogAsync(db, HttpContext, u.UserName, "email link timed out, new link emailed");
            await PartnerTracking.RecordAsync(db, u.Email, "email_sent", "new_link");
            State = "renewed"; Sent = Mask(u.Email!);
            return Page();
        }
        // mail isn't working: the owners get a request instead (the row is the record even if their email fails too)
        await QuickSignIn.LogAsync(db, HttpContext, u.UserName, $"email link timed out, new link NOT emailed ({mail.LastError})");
        return await AskAsync(u, $"asked for a new link, but the email didn't go ({mail.LastError})");
    }

    /// <summary>"Link timed out – request a new login": over a month past the link's end (or data-room access ended) – an Admin ›
    /// Requests ticket, once per link.</summary>
    public async Task<IActionResult> OnPostAskAsync()
    {
        var (u, why) = await QuickSignIn.AskedAsync(users, Uid, T);
        if (u is null) { State = why!; return Page(); }
        return await AskAsync(u, "clicked \"Link timed out – request a new login\"");
    }

    async Task<IActionResult> AskAsync(IdentityUser u, string what)
    {
        var access = await db.Partners.FindAsync(u.Id);
        var who = string.IsNullOrWhiteSpace(access?.Company) ? u.Email : $"{u.Email} ({access!.Company})";
        var r = new UserRequests.Row
        {
            UserId = u.Id, UserName = u.UserName, UserEmail = u.Email, Role = "Partner", Kind = "problem",
            Subject = "Link timed out – new login requested",
            Body = $"{who} opened the one-click sign-in link from their welcome email after it had timed out and {what}.\n\n"
                 + (access?.ExpiresUtc is { } exp && exp < DateTime.UtcNow ? $"Their data-room access ended {exp:yyyy-MM-dd}.\n\n" : "")
                 + "To let them back in: Admin › People › Logins – resend their welcome email, or set a new password and send it to them.",
            PageUrl = "/Account/Welcome", PageTitle = "Welcome – link timed out", ViewName = "page",
        };
        var id = await UserRequests.AddFromSiteAsync(db, mail, cfg, env, Seo.LinkBase(HttpContext), r);
        await QuickSignIn.LogAsync(db, HttpContext, u.UserName, $"email link timed out, asked for a new login (request #{id})");
        await PartnerTracking.RecordAsync(db, u.Email, "new_login_requested", $"request #{id}");
        State = "asked"; Sent = $"#{id}";
        return Page();
    }

    /// <summary>"a•••@example.com" – enough to recognise, not enough to learn someone's address from a forwarded link.</summary>
    static string Mask(string email) => email.IndexOf('@') is var at and > 0 ? email[0] + "•••" + email[at..] : "your email";
}
