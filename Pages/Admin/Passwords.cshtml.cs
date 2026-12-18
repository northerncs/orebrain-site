using OreBrain.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace OreBrain.Pages.Admin;

/// <summary>Was Admin › Passwords; since 2026-11-02 Set password is on Admin › People › Logins › Edit, and /Admin/Passwords
/// sends you there. The rules (owner 2026-10-24: "can admin set the password in the admin panel" → "only supper and admins can set
/// passwords"): every Admin (Owner) and the Super user can set a login's password on Edit (an Admin only for
/// logins below Super admin). An Admin can't set a Super user's password – only a Super user can. Investors and Public never reach /Admin. The password
/// must pass the site's rules; it is never stored readable, shown again, emailed or logged (Activity gets "(password set) email").
/// Setting it clears a wrong-password lockout and signs that login out everywhere (new security stamp); a Public (locked) login
/// stays locked, and two-step stays as it was.</summary>
public class PasswordsModel : PageModel
{
    public IActionResult OnGet() => Redirect("/Admin/People");

    /// <summary>Sets <paramref name="u"/>'s password for the signed-in <paramref name="by"/> and says what happened (for the page's
    /// message). Shared with Admin › Users › Edit.</summary>
    public static async Task<string> SetPasswordAsync(AppDbContext db, UserManager<IdentityUser> users, System.Security.Claims.ClaimsPrincipal by,
                                                      HttpContext http, IdentityUser u, string? newPassword, string? confirmPassword)
    {
        if (!by.IsInRole(Seeder.SuperRole) && (!by.IsInRole(Seeder.AdminRole) || await users.IsInRoleAsync(u, Seeder.SuperRole)))
            return $"Password not set: only a Super admin can set {u.Email}'s password.";
        if (string.IsNullOrEmpty(newPassword)) return "Password not set: type a new password.";
        if (newPassword != confirmPassword) return "Password not set: the two passwords don't match.";
        var res = await users.ResetPasswordAsync(u, await users.GeneratePasswordResetTokenAsync(u), newPassword);
        if (!res.Succeeded) return "Password not set: " + string.Join(" ", res.Errors.Select(e => e.Description));
        await users.ResetAccessFailedCountAsync(u);
        if (u.LockoutEnd is { } end && end > DateTimeOffset.UtcNow && end < DateTimeOffset.MaxValue.AddYears(-1))
            await users.SetLockoutEndDateAsync(u, null);   // a wrong-password lockout ends; a Public (locked) login stays locked
        db.AccessLogs.Add(new AccessLog { UserName = by.Identity?.Name, Path = $"(password set) {u.Email}", Ip = OreBrain.Services.SignInSecurity.ClientIp(http) });
        await db.SaveChangesAsync();
        return $"New password set for {u.Email}. Tell them yourself – it isn't emailed or shown again. They're signed out everywhere and sign in with it now.";
    }
}
