using System.Security.Claims;
using OreBrain.Data;
using Microsoft.EntityFrameworkCore;

namespace OreBrain.Services;

/// <summary>
/// Who sees what (copied from kirklandgold.com 2026-12-18; only the level helpers – the /files endpoint and per-set document store are TODO).
/// button (DocumentApi) offers exactly the files /files would serve, with the same rules (File Management, 2026-10-15/16).
/// </summary>
public static class ProtectedFileAccess
{
    public static Audience AudienceOf(ClaimsPrincipal u) =>
        u.IsInRole(Seeder.AdminRole) ? Audience.Internal :
        u.IsInRole(Seeder.DataRoomRole) ? Audience.DataRoom : Audience.Public;

    /// <summary>The view this request is shown in: the sign-in's own level, or a lower one picked in the header's View
    /// switch (cookie kg_view) – never higher (the same rule as Program.ViewOf).</summary>
    public static Audience ViewOf(HttpContext h)
    {
        var max = AudienceOf(h.User);
        Audience? want = h.Request.Cookies["kg_view"] switch
        {
            "public" => Audience.Public, "partner" => Audience.DataRoom, "owner" => Audience.Internal, _ => null
        };
        return want is { } w && w < max ? w : max;
    }

    /// <summary>The visitor as the View switch shows them (owner 2026-10-21: the Data room and Documents follow the switch):
    /// the same sign-in with its roles lowered to the chosen view. Use it for what a page or feed lists, never to grant more.</summary>
    public static ClaimsPrincipal AsViewed(HttpContext h)
    {
        var u = h.User; var view = ViewOf(h);
        if (view == AudienceOf(u) || u.Identity is not ClaimsIdentity id) return u;
        var lowered = new ClaimsIdentity(id.Claims.Where(c => c.Type != id.RoleClaimType), id.AuthenticationType, id.NameClaimType, id.RoleClaimType);
        if (view >= Audience.DataRoom) lowered.AddClaim(new Claim(id.RoleClaimType, Seeder.DataRoomRole));
        return new ClaimsPrincipal(lowered);
    }

    // ---------- Downloads (owner 2026-10-21: "Only admin can download anything"; security audit C2/H1-H10)
    // Partners and the public may look at a file in the browser, never save it: no download name, Content-Disposition inline,
    // and only types a browser shows itself. Anything a browser would just save (.geoh5, .xlsx, .zip, .docx…) is Owner only,
    // except when the Documents viewer fetches it to draw it in the page (header X-KG-Preview: 1, which a plain link or
    // address bar can't send). The bytes still reach the viewer's browser, so this stops the site offering downloads; it is
    // not a wall against a partner with developer tools.
    static readonly HashSet<string> Inline = new(StringComparer.OrdinalIgnoreCase)
    {
        ".pdf", ".jpg", ".jpeg", ".png", ".gif", ".webp", ".bmp", ".avif", ".svg",
        ".mp4", ".webm", ".m4v", ".mov", ".ogg", ".mp3", ".wav", ".m4a",
    };
    // types that can run script when opened from our own address: sandboxed (no script, no sign-in cookie use) for everyone
    static readonly HashSet<string> Active = new(StringComparer.OrdinalIgnoreCase) { ".html", ".htm", ".svg", ".xml", ".xhtml", ".shtml", ".mht", ".mhtml" };

    public static bool ShowsInline(string path) => Inline.Contains(Path.GetExtension(path));
    public static bool IsOwner(ClaimsPrincipal u) => AudienceOf(u) == Audience.Internal;

}
