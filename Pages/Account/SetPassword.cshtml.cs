using System.ComponentModel.DataAnnotations;
using OreBrain.Data;
using OreBrain.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace OreBrain.Pages.Account;

/// <summary>A new partner chooses a password from the link emailed when their application was enabled (Pages/Partners/Approve).
/// The link is an Identity password-reset token: it works once, and stops working if the account changes. A partner is then signed in
/// and goes straight to the Ore Brain map (quick flow, owner 2026-10-23); an owner still signs in with two-step.</summary>
public class SetPasswordModel(UserManager<IdentityUser> users, SignInManager<IdentityUser> signIn, AppDbContext db) : PageModel
{
    [BindProperty(SupportsGet = true)] public string? Uid { get; set; }
    [BindProperty(SupportsGet = true)] public string? Code { get; set; }
    [BindProperty, Required, MinLength(PasswordRules.MinLength, ErrorMessage = "That password is too short."), DataType(DataType.Password)] public string Password { get; set; } = "";
    [BindProperty, Required, Compare(nameof(Password), ErrorMessage = "The two passwords don't match."), DataType(DataType.Password)] public string Confirm { get; set; } = "";
    public string? Email { get; private set; }
    public string? Error { get; private set; }

    public async Task<IActionResult> OnGetAsync()
    {
        if (Uid is null || Code is null || await users.FindByIdAsync(Uid) is not { } u) return NotFound();
        Email = u.Email;
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (Uid is null || Code is null || await users.FindByIdAsync(Uid) is not { } u) return NotFound();
        Email = u.Email;
        if (!ModelState.IsValid) return Page();
        var res = await LongLinkTokenProvider.ResetAsync(users, u, Code, Password);   // (a one-day link, or Admin › People's 30-day one)
        if (!res.Succeeded)
        {
            Error = res.Errors.Any(e => e.Code == "InvalidToken")
                ? "This link has already been used or has expired. Email info@orebrain.ca for a new one."
                : string.Join(" ", res.Errors.Select(e => e.Description));
            return Page();
        }
        await PartnerTracking.RecordAsync(db, u.Email ?? u.UserName, "password_set");
        if (await users.IsInRoleAsync(u, Seeder.AdminRole) || u.TwoFactorEnabled) return Redirect("/Account/Login?set=1");
        await signIn.SignInAsync(u, QuickSignIn.Remember(owner: false));   // remembers this computer, like the other sign-ins (owner 2026-10-24)
        await QuickSignIn.LogAsync(db, HttpContext, u.UserName, "sign-in, password chosen");
        return Redirect(await QuickSignIn.MapHomeAsync(db, u.UserName));
    }
}
