using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace OreBrain.Services;

/// <summary>The Admin › People "choose a password" link lasts 30 days (owner 2026-11-20: "Can you set the password link work for 30 days?").
/// It is still an Identity password-reset token – it works once and stops working when the password or account changes (the token holds
/// the security stamp) – but made by its own provider with its own 30-day life, so the site's other reset links (Mailing, partner
/// approval, Setup, the Seeder's) keep Identity's one day. Registered in Program.cs (AddTokenProvider); /Account/SetPassword takes either
/// kind through <see cref="ResetAsync"/>. Its own Name keeps the two kinds apart: a one-day token can't pass as a 30-day one.</summary>
public sealed class LongLinkTokenProvider(IDataProtectionProvider protection, IOptions<LongLinkTokenProviderOptions> options,
                                          ILogger<DataProtectorTokenProvider<IdentityUser>> log)
    : DataProtectorTokenProvider<IdentityUser>(protection, options, log)
{
    public const string Name = "KgLongLink";
    public const int Days = 30;

    /// <summary>A 30-day, one-use "choose a password" token for this login.</summary>
    public static Task<string> MakeAsync(UserManager<IdentityUser> users, IdentityUser u) =>
        users.GenerateUserTokenAsync(u, Name, UserManager<IdentityUser>.ResetPasswordTokenPurpose);

    /// <summary>Sets the password from a link's code: Identity's own one-day token first, then this 30-day one.</summary>
    public static async Task<IdentityResult> ResetAsync(UserManager<IdentityUser> users, IdentityUser u, string code, string password)
    {
        var res = await users.ResetPasswordAsync(u, code, password);
        if (res.Succeeded || !res.Errors.Any(e => e.Code == nameof(IdentityErrorDescriber.InvalidToken))) return res;
        return await users.VerifyUserTokenAsync(u, Name, UserManager<IdentityUser>.ResetPasswordTokenPurpose, code)
            ? await users.ResetPasswordAsync(u, await users.GeneratePasswordResetTokenAsync(u), password)
            : res;
    }
}

public sealed class LongLinkTokenProviderOptions : DataProtectionTokenProviderOptions
{
    public LongLinkTokenProviderOptions() { Name = LongLinkTokenProvider.Name; TokenLifespan = TimeSpan.FromDays(LongLinkTokenProvider.Days); }
}
