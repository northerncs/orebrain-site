using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using NCS.Apps.Common;
using OreBrain.Data;
using OreBrain.Services;

namespace OreBrain.Pages.Admin;

/// <summary>Where Web Management's button for Ore Brain lands (Services/CmsConnect.cs). WM posts a signed, one-time, 60-second pass from
/// its own page, so there is no anti-forgery token: the pass is the proof (NCS.Apps.Common Bridge). The pass only says who the person is
/// in the CMS; Ore Brain lets them in as its own login with the same email, never makes one, and keeps its own roles and set grants.
/// Partners whose access has ended are refused as on the sign-in page. Admin logins only while Bridge:AdminsMayUse is true.</summary>
[AllowAnonymous, IgnoreAntiforgeryToken]
public class BridgeModel(Bridge bridge, SignInManager<IdentityUser> signIn, UserManager<IdentityUser> users, AppDbContext db,
    IConfiguration cfg, ILogger<BridgeModel> log) : PageModel
{
    public string? Problem { get; private set; }

    public IActionResult OnGet() => RedirectToPage("/Account/Login");

    public async Task<IActionResult> OnPostAsync(string? pass)
    {
        var (who, why) = bridge.Check(pass);
        if (who is null)
        {
            log.LogWarning("CMS sign-in pass refused: {Problem}", why);
            await QuickSignIn.LogAsync(db, HttpContext, "(cms)", "failed sign-in from the CMS, " + why);
            Problem = "The sign-in from the CMS could not be checked (it may have expired). Go back to the CMS and press the button again.";
            return Page();
        }
        var user = await users.FindByEmailAsync(who.Email);
        if (user is null || await users.IsLockedOutAsync(user))
        {
            await QuickSignIn.LogAsync(db, HttpContext, who.Email, user is null ? "failed sign-in from the CMS, no such login" : "failed sign-in from the CMS, locked out");
            Problem = "Your CMS login has no Ore Brain login with the same email. Ask us to add you, or sign in with your Ore Brain login.";
            return Page();
        }
        if (await db.Partners.FindAsync(user.Id) is { ExpiresUtc: { } exp } && exp < DateTime.UtcNow)
        {
            await QuickSignIn.LogAsync(db, HttpContext, user.UserName, "failed sign-in from the CMS, access ended");
            Problem = "Your access to Ore Brain has ended.";
            return Page();
        }
        if (await users.IsInRoleAsync(user, Seeder.AdminRole) && !cfg.GetValue<bool>("Bridge:AdminsMayUse"))
        {
            await QuickSignIn.LogAsync(db, HttpContext, user.UserName, "failed sign-in from the CMS, admin login (sign in here instead)");
            Problem = "Admin logins sign in on Ore Brain's own sign-in page (it asks for the second step).";
            return Page();
        }
        await signIn.SignOutAsync();
        await signIn.SignInAsync(user, isPersistent: false, "cms");
        await QuickSignIn.LogAsync(db, HttpContext, user.UserName, "sign-in from the CMS");
        var back = who.ReturnTo is { } r && Url.IsLocalUrl(r) ? r : null;
        return LocalRedirect(back ?? await QuickSignIn.MapHomeAsync(db, user.UserName, null));
    }
}
