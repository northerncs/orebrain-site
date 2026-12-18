using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Text.RegularExpressions;
using OreBrain.Data;
using OreBrain.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace OreBrain.Pages.Admin;

/// <summary>
/// The signed-in Owner's own sign-in security (owner 2026-10-22, security audit M4; Knowledge Base\82 section 5):
///  * an optional sign-in name, usable instead of the email (owner 2026-10-24: email stays the login; Pages/Account/Login.cshtml.cs);
///  * optional two-step sign-in with an authenticator app (Microsoft / Google Authenticator, 1Password …) and 10 recovery codes,
///    shown once. Required only with Security:RequireOwnerTwoStep (Services/SignInSecurity.cs).
/// The setup key is shown as text and as an otpauth:// link (tap it on the phone); no QR picture, which would need a new
/// library installed.
/// </summary>
public class SecurityModel(UserManager<IdentityUser> users, SignInManager<IdentityUser> signIn) : PageModel
{
    public IdentityUser? Me { get; private set; }
    public bool TwoStepOn { get; private set; }
    public string? SetupKey { get; private set; }
    public string? SetupLink { get; private set; }
    public string[]? NewCodes { get; private set; }
    public int CodesLeft { get; private set; }
    public string? Flash { get; private set; }
    public string? Error { get; private set; }
    public bool Need => Request.Query["need"] == "1" && !TwoStepOn;

    [BindProperty] public string? NewName { get; set; }
    [BindProperty] public string? Code { get; set; }

    static readonly Regex NameRule = new("^[A-Za-z0-9._-]{4,40}$");

    async Task<IdentityUser?> LoadAsync()
    {
        Me = await users.GetUserAsync(User);
        if (Me is null) return null;
        TwoStepOn = Me.TwoFactorEnabled;
        CodesLeft = TwoStepOn ? await users.CountRecoveryCodesAsync(Me) : 0;
        if (!TwoStepOn)
        {
            var key = await users.GetAuthenticatorKeyAsync(Me);
            if (string.IsNullOrEmpty(key)) { await users.ResetAuthenticatorKeyAsync(Me); key = await users.GetAuthenticatorKeyAsync(Me); }
            SetupKey = string.Join(" ", key!.ToLowerInvariant().Chunk(4).Select(c => new string(c)));
            var label = Uri.EscapeDataString("Ore Brain:" + Me.UserName);
            SetupLink = $"otpauth://totp/{label}?secret={key}&issuer={Uri.EscapeDataString("Ore Brain")}&digits=6";
        }
        return Me;
    }

    public async Task<IActionResult> OnGetAsync() => await LoadAsync() is null ? NotFound() : Page();

    public async Task<IActionResult> OnPostNameAsync()
    {
        if (await LoadAsync() is not { } me) return NotFound();
        var name = (NewName ?? "").Trim();
        if (!NameRule.IsMatch(name)) { Error = "Use 4 to 40 letters, numbers, dots, dashes or underscores – no @, so it can't be an email address."; return Page(); }
        if (await users.FindByNameAsync(name) is { } other && other.Id != me.Id) { Error = "That name is taken. Pick another."; return Page(); }
        var res = await users.SetUserNameAsync(me, name);
        if (!res.Succeeded) { Error = string.Join(" ", res.Errors.Select(e => e.Description)); return Page(); }
        await signIn.RefreshSignInAsync(me);   // (keeps the two-step claim if this sign-in had it)
        await LoadAsync();
        Flash = $"Your sign-in name is now \"{name}\". You can sign in with it or with your email.";
        return Page();
    }

    public async Task<IActionResult> OnPostEnableAsync()
    {
        if (await LoadAsync() is not { } me) return NotFound();
        if (me.TwoFactorEnabled) return Page();
        var code = (Code ?? "").Replace(" ", "").Trim();
        if (!await users.VerifyTwoFactorTokenAsync(me, users.Options.Tokens.AuthenticatorTokenProvider, code))
        {
            Error = "That code didn't work. Check that the app shows \"Ore Brain\" and that your phone's clock is right, then try the newest code.";
            return Page();
        }
        await users.SetTwoFactorEnabledAsync(me, true);
        NewCodes = (await users.GenerateNewTwoFactorRecoveryCodesAsync(me, 10))?.ToArray();
        // the code was just checked, so this sign-in counts as two-step from now on
        await signIn.SignInWithClaimsAsync(me, isPersistent: false, [new Claim(SignInSecurity.MfaClaim, SignInSecurity.MfaValue)]);
        await LoadAsync();
        Flash = "Two-step sign-in is on.";
        return Page();
    }

    public async Task<IActionResult> OnPostCodesAsync()
    {
        if (await LoadAsync() is not { } me || !me.TwoFactorEnabled) return NotFound();
        NewCodes = (await users.GenerateNewTwoFactorRecoveryCodesAsync(me, 10))?.ToArray();
        CodesLeft = 10;
        Flash = "New recovery codes made. The old ones no longer work.";
        return Page();
    }
}
