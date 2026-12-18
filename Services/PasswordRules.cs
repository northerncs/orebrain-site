namespace OreBrain.Services;

/// <summary>The one password-length rule: Identity (Program.cs) and every set-password form read it.
/// 10 characters (audit 2026-11-04 A4; was 1 while the owner tested with the a / i / p logins, owner 2026-10-24: "for now bypass
/// password limits", with "put it back to 10 before go-live"). Keep it at or below the length of the passwords the welcome and
/// Mailing emails make (QuickSignIn.NewPassword, 10), or those logins can't be created. Identity checks the length only when a
/// password is set, so passwords already saved keep working until they are changed.</summary>
public static class PasswordRules
{
    public const int MinLength = 10;
}
