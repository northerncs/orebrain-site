using System.ComponentModel.DataAnnotations;
using OreBrain.Data;
using OreBrain.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace OreBrain.Pages.Account;

/// <summary>Second step of an Owner's sign-in (owner 2026-10-22): the 6-digit code from the authenticator app, or one of the
/// recovery codes shown when two-step sign-in was set up (each works once). "Remember this computer" skips the code on this
/// browser for 30 days. Counts toward the sign-in rate limit and the account lockout like a wrong password.</summary>
public class LoginWith2faModel(SignInManager<IdentityUser> signIn, AppDbContext db) : PageModel
{
    [BindProperty, Required] public string Code { get; set; } = "";
    [BindProperty] public bool Remember { get; set; }
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }
    public string? Error { get; set; }

    public async Task<IActionResult> OnGetAsync() =>
        await signIn.GetTwoFactorAuthenticationUserAsync() is null ? Redirect("/Account/Login") : Page();

    public async Task<IActionResult> OnPostAsync()
    {
        if (await signIn.GetTwoFactorAuthenticationUserAsync() is not { } user) return Redirect("/Account/Login");
        if (!ModelState.IsValid) { Error = "Enter the code."; return Page(); }
        var code = Code.Replace(" ", "").Trim();
        var res = code.Length == 6 && code.All(char.IsDigit)
            ? await signIn.TwoFactorAuthenticatorSignInAsync(code, isPersistent: false, rememberClient: Remember)
            : await signIn.TwoFactorRecoveryCodeSignInAsync(code.ToUpperInvariant());
        if (res.Succeeded)
        {
            await QuickSignIn.LogAsync(db, HttpContext, user.UserName, "sign-in, two-step");
            return LocalRedirect(await QuickSignIn.MapHomeAsync(db, user.UserName, Url.IsLocalUrl(ReturnUrl) ? ReturnUrl : null));
        }
        await QuickSignIn.LogAsync(db, HttpContext, user.UserName, res.IsLockedOut ? "failed sign-in, two-step locked out" : "failed sign-in, wrong two-step code");
        Error = res.IsLockedOut ? "Too many attempts. Try again in 15 minutes." : "That code didn't work. Check the time on your phone, or use a recovery code.";
        return Page();
    }
}
