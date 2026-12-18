using System.ComponentModel.DataAnnotations;
using OreBrain.Data;
using OreBrain.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace OreBrain.Pages.Account;

/// <summary>
/// Sign-in. Everyone signs in with their email (owner 2026-10-24: "keep email as login, allow also for username but don't
/// require"); an Owner who picked a sign-in name on /Admin/Security can use it instead. Two-step is optional
/// (owner 2026-10-24); anyone who has it on goes on to /Account/LoginWith2fa. An ended partner is told so only after the
/// right password (audit L1).
/// </summary>
public class LoginModel(SignInManager<IdentityUser> signIn, UserManager<IdentityUser> users, AppDbContext db, IConfiguration cfg) : PageModel
{
    [BindProperty, Required] public string Email { get; set; } = "";   // the email, or an owner's sign-in name
    [BindProperty, Required, DataType(DataType.Password)] public string Password { get; set; } = "";
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }
    /// <summary>"Keep me signed in on this computer" (owner 2026-10-24: "Is it possible to remember the machine they were on?"):
    /// on by default – investors 30 days, owners 7 (Services/QuickSignIn.cs).</summary>
    [BindProperty] public bool Remember { get; set; } = true;
    public string? Error { get; set; }
    const string NoMatch = "That sign-in and password don't match.";

    public async Task<IActionResult> OnPostAsync()
    {
        if (!ModelState.IsValid) { Error = "Enter your email and password."; return Page(); }

        var name = Email.Trim();
        var user = await users.FindByNameAsync(name);
        // someone whose sign-in name is not their email still signs in with the email
        if (user is null && name.Contains('@') && await users.FindByEmailAsync(name) is { } byEmail) user = byEmail;
        // every sign-in and failed sign-in is logged with the IP and the browser (owner 2026-10-24: "We do need to record IP and every login")
        if (user is null) { await QuickSignIn.LogAsync(db, HttpContext, name, "failed sign-in, no such login"); Error = NoMatch; return Page(); }

        var res = await signIn.PasswordSignInAsync(user, Password, isPersistent: Remember, lockoutOnFailure: true);
        if (res.RequiresTwoFactor) return RedirectToPage("/Account/LoginWith2fa", new { ReturnUrl });
        if (res.Succeeded)
        {
            if (await db.Partners.FindAsync(user.Id) is { ExpiresUtc: { } exp } && exp < DateTime.UtcNow)
            {
                await signIn.SignOutAsync();
                await QuickSignIn.LogAsync(db, HttpContext, user.UserName, "failed sign-in, access ended");
                Error = "Your data-room access has ended. Contact us to renew it.";
                return Page();
            }
            if (Remember) await signIn.SignInAsync(user, QuickSignIn.Remember(await users.IsInRoleAsync(user, Seeder.AdminRole)), "pwd");
            await QuickSignIn.LogAsync(db, HttpContext, user.UserName, Remember ? "sign-in, remembered" : "sign-in");
            // when two-step is required, an Owner without it yet goes straight to set it up (Services/SignInSecurity.cs)
            if (SignInSecurity.TwoStepRequired(cfg) && !user.TwoFactorEnabled && await users.IsInRoleAsync(user, Seeder.AdminRole))
                return Redirect("/Admin/Security?need=1");
            // everyone lands on the Ore Brain map in 3D, the intro card on their first sign-in (QuickSignIn.MapHomeAsync)
            return LocalRedirect(await QuickSignIn.MapHomeAsync(db, user.UserName, Url.IsLocalUrl(ReturnUrl) ? ReturnUrl : null));
        }
        await QuickSignIn.LogAsync(db, HttpContext, user.UserName, res.IsLockedOut ? "failed sign-in, locked out" : "failed sign-in, wrong password");
        // (audit 2026-11-04 E2: a way out for someone locked out – the phone number from Admin › Site settings)
        Error = res.IsLockedOut ? $"Too many attempts. Try again in 15 minutes, or call us at {SiteSettings.Now.Phone}." : NoMatch;
        return Page();
    }
}
