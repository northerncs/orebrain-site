using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using OreBrain.Data;
using OreBrain.Services;

namespace OreBrain.Pages.Admin;

/// <summary>Admin › Highlight sets (2026-12-18): list the sets and add one (/Admin/Sets); edit one set - name, branding, who sees it,
/// its properties and claim numbers, its private documents (/Admin/Sets/{id}). A set is data: a new client = a new set here.</summary>
public class SetsModel(AppDbContext db, UserManager<IdentityUser> users, IWebHostEnvironment env) : PageModel
{
    [TempData] public string? Flash { get; set; }
    [FromRoute] public int? Id { get; set; }

    public List<HighlightSet> Sets { get; private set; } = [];
    public Dictionary<int, (int props, int nbrs, int people, int docs)> Counts { get; private set; } = [];
    public HighlightSet? Set { get; private set; }
    public List<(IdentityUser user, HighlightSetAccess access)> People { get; private set; } = [];
    public List<HighlightDoc> Docs { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync()
    {
        if (Id is null)
        {
            Sets = await db.HighlightSets.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Name).ToListAsync();
            var p = await db.HighlightProperties.GroupBy(x => new { x.SetId, x.IsNeighbour }).Select(g => new { g.Key.SetId, g.Key.IsNeighbour, N = g.Count() }).ToListAsync();
            var a = await db.HighlightSetAccess.GroupBy(x => x.SetId).Select(g => new { SetId = g.Key, N = g.Count() }).ToListAsync();
            var d = await db.HighlightDocs.Where(x => !x.Hidden).GroupBy(x => x.SetId).Select(g => new { SetId = g.Key, N = g.Count() }).ToListAsync();
            foreach (var s in Sets)
                Counts[s.Id] = (p.Where(x => x.SetId == s.Id && !x.IsNeighbour).Sum(x => x.N), p.Where(x => x.SetId == s.Id && x.IsNeighbour).Sum(x => x.N),
                    a.FirstOrDefault(x => x.SetId == s.Id)?.N ?? 0, d.FirstOrDefault(x => x.SetId == s.Id)?.N ?? 0);
            return Page();
        }
        Set = await db.HighlightSets.AsNoTracking().Include(s => s.Properties.OrderBy(p => p.IsNeighbour).ThenBy(p => p.SortOrder)).ThenInclude(p => p.Claims)
            .FirstOrDefaultAsync(s => s.Id == Id);
        if (Set is null) return NotFound();
        var acc = await db.HighlightSetAccess.AsNoTracking().Where(x => x.SetId == Set.Id).ToListAsync();
        var ids = acc.Select(x => x.UserId).ToList();
        var us = await users.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToListAsync();
        People = acc.Select(x => (us.FirstOrDefault(u => u.Id == x.UserId)!, x)).Where(x => x.Item1 is not null).OrderBy(x => x.Item1.Email).ToList();
        Docs = await db.HighlightDocs.AsNoTracking().Where(x => x.SetId == Set.Id).OrderBy(x => x.Hidden).ThenByDescending(x => x.UploadedUtc).ToListAsync();
        return Page();
    }

    string Who => User.Identity?.Name ?? "admin";
    static string? T(string? s, int max) => string.IsNullOrWhiteSpace(s) ? null : s.Trim()[..Math.Min(s.Trim().Length, max)];
    IActionResult Back(string msg, string? frag = null) { Flash = msg; return RedirectToPage(null, null, new { id = Id }, frag); }

    public async Task<IActionResult> OnPostCreateAsync(string name)
    {
        name = T(name, 120) ?? "";
        if (name.Length == 0) { Flash = "Give the new set a name."; return RedirectToPage(); }
        var slug = Regex.Replace(name.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
        if (slug.Length == 0) slug = "set";
        var baseSlug = slug; var n = 2;
        while (await db.HighlightSets.AnyAsync(s => s.Slug == slug)) slug = $"{baseSlug}-{n++}";
        var set = new HighlightSet
        {
            Name = name, Slug = slug, LogoText = new string(name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => char.ToUpperInvariant(w[0])).Take(3).ToArray()),
            SortOrder = (await db.HighlightSets.MaxAsync(s => (int?)s.SortOrder) ?? 0) + 10,
        };
        db.HighlightSets.Add(set);
        await db.SaveChangesAsync();
        Flash = $"Set \"{name}\" added. Fill in its details below.";
        return RedirectToPage(null, null, new { id = set.Id }, null);
    }

    public async Task<IActionResult> OnPostSaveSetAsync(string name, string? client, string? blurb, string? logoText, string? logoPath,
        string? colourMain, string? colourAccent, string? colourNeighbour, string? contact, SetVisibility visibility, bool isDefault, bool confirmed, string? note, int sortOrder)
    {
        var s = await db.HighlightSets.FindAsync(Id);
        if (s is null) return NotFound();
        if (string.IsNullOrWhiteSpace(name)) return Back("The set needs a name.");
        s.Name = T(name, 120)!; s.Client = T(client, 160); s.Blurb = T(blurb, 2000); s.LogoText = T(logoText, 8);
        s.LogoPath = logoPath is { } lp && lp.Trim().StartsWith('/') && !lp.Trim().StartsWith("//") ? T(lp, 300) : null;
        s.ColourMain = HighlightSets.CleanColour(colourMain) ?? s.ColourMain;
        s.ColourAccent = HighlightSets.CleanColour(colourAccent) ?? s.ColourAccent;
        s.ColourNeighbour = HighlightSets.CleanColour(colourNeighbour) ?? s.ColourNeighbour;
        s.Contact = T(contact, 300); s.Visibility = visibility; s.Confirmed = confirmed; s.Note = T(note, 2000); s.SortOrder = sortOrder;
        if (isDefault && !s.IsDefault) await db.HighlightSets.Where(x => x.Id != s.Id).ExecuteUpdateAsync(x => x.SetProperty(y => y.IsDefault, false));
        s.IsDefault = isDefault; s.UpdatedUtc = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return Back("Set saved.", "set");
    }

    public async Task<IActionResult> OnPostSavePropertyAsync(int propId, string name, string? operatorName, string? ticker, string? commodity, string? stage,
        string? area, string? blurb, bool isNeighbour, bool confirmed, string? sourceNote, string? claims, double? lat, double? lon, int sortOrder,
        string? mlasClient, string? mlasTownships, double? mlasNearKm)
    {
        if (await db.HighlightSets.FindAsync(Id) is null) return NotFound();
        if (string.IsNullOrWhiteSpace(name)) return Back("A property needs a name.", "props");
        var p = propId == 0 ? new HighlightProperty { SetId = Id!.Value } : await db.HighlightProperties.Include(x => x.Claims).FirstOrDefaultAsync(x => x.Id == propId && x.SetId == Id);
        if (p is null) return NotFound();
        p.Name = T(name, 160)!; p.Operator = T(operatorName, 160); p.Ticker = T(ticker, 20); p.Commodity = T(commodity, 120); p.Stage = T(stage, 60);
        p.Area = T(area, 160); p.Blurb = T(blurb, 2000); p.IsNeighbour = isNeighbour; p.Confirmed = confirmed; p.SourceNote = T(sourceNote, 1000);
        p.Lat = lat is >= 41 and <= 57.5 ? lat : null; p.Lon = lon is >= -95.5 and <= -74 ? lon : null;   // Ontario's box, roughly
        p.MlasClient = T(new string((mlasClient ?? "").Where(char.IsDigit).ToArray()), 20);
        p.MlasTownships = T(mlasTownships, 400);
        p.MlasNearKm = mlasNearKm is > 0 and <= 50 ? mlasNearKm : null;
        p.SortOrder = propId == 0 && sortOrder == 0 ? (await db.HighlightProperties.Where(x => x.SetId == Id).MaxAsync(x => (int?)x.SortOrder) ?? 0) + 10 : sortOrder;
        // the typed-in numbers only; the MLAS pull keeps its own ("mlas") numbers
        var want = HighlightSets.ParseClaims(claims);
        db.HighlightClaims.RemoveRange(p.Claims.Where(c => c.Source != "mlas" && !want.Any(w => w.Number.Equals(c.Number, StringComparison.OrdinalIgnoreCase))));
        foreach (var w in want)
        {
            var have = p.Claims.FirstOrDefault(c => c.Number.Equals(w.Number, StringComparison.OrdinalIgnoreCase));
            if (have is null) p.Claims.Add(w); else { have.Kind = w.Kind; have.Source = "manual"; }
        }
        if (propId == 0) db.HighlightProperties.Add(p);
        await db.SaveChangesAsync();
        return Back(propId == 0 ? $"Added {p.Name}." : $"Saved {p.Name}.", "props");
    }

    /// <summary>Refresh from MLAS: pulls the set's tenure by its rules and rebuilds the outlines (a minute or two).</summary>
    public async Task<IActionResult> OnPostPullAsync()
    {
        if (await db.HighlightSets.FindAsync(Id) is null) return NotFound();
        try
        {
            var r = await Mlas.PullAsync(db, Id, HttpContext.RequestAborted);
            return Back("MLAS pull done. " + string.Join(" ", r.Select(x => x.Report)), "props");
        }
        catch (Exception e) { return Back("MLAS pull failed, nothing changed: " + e.Message, "props"); }
    }

    public async Task<IActionResult> OnPostDeletePropertyAsync(int propId)
    {
        var p = await db.HighlightProperties.FirstOrDefaultAsync(x => x.Id == propId && x.SetId == Id);
        if (p is null) return NotFound();
        db.HighlightProperties.Remove(p);
        await db.SaveChangesAsync();
        return Back($"Removed {p.Name} from the set.", "props");
    }

    public async Task<IActionResult> OnPostGrantAsync(string email)
    {
        if (await db.HighlightSets.FindAsync(Id) is null) return NotFound();
        var u = string.IsNullOrWhiteSpace(email) ? null : await users.FindByEmailAsync(email.Trim()) ?? await users.FindByNameAsync(email.Trim());
        if (u is null) return Back($"No login for \"{email}\". Add the person under People first.", "people");
        if (!await db.HighlightSetAccess.AnyAsync(a => a.SetId == Id && a.UserId == u.Id))
        {
            db.HighlightSetAccess.Add(new HighlightSetAccess { SetId = Id!.Value, UserId = u.Id, GrantedBy = Who });
            await db.SaveChangesAsync();
        }
        return Back($"{u.Email} now sees this set and its documents.", "people");
    }

    public async Task<IActionResult> OnPostRevokeAsync(string userId)
    {
        await db.HighlightSetAccess.Where(a => a.SetId == Id && a.UserId == userId).ExecuteDeleteAsync();
        return Back("Access removed.", "people");
    }

    public async Task<IActionResult> OnPostUploadAsync(IFormFile? file, string? title, string? kind)
    {
        if (await db.HighlightSets.FindAsync(Id) is null) return NotFound();
        if (file is null || file.Length == 0) return Back("Choose a file to upload.", "docs");
        if (file.Length > 200L * 1024 * 1024) return Back("That file is over 200 MB.", "docs");
        var folder = HighlightSets.DocFolder(env, Id!.Value);
        Directory.CreateDirectory(folder);
        var tmp = Path.Combine(folder, $"upload-{Guid.NewGuid():N}.tmp");
        string sha;
        await using (var fs = System.IO.File.Create(tmp)) { await file.CopyToAsync(fs); }
        await using (var rs = System.IO.File.OpenRead(tmp)) sha = Convert.ToHexString(await SHA256.HashDataAsync(rs)).ToLowerInvariant();
        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (ext.Length > 10 || !Regex.IsMatch(ext, @"^(\.[a-z0-9]+)?$")) ext = "";
        var stored = sha + ext;
        var dest = Path.Combine(folder, stored);
        if (System.IO.File.Exists(dest)) System.IO.File.Delete(tmp); else System.IO.File.Move(tmp, dest);
        db.HighlightDocs.Add(new HighlightDoc
        {
            SetId = Id.Value, Title = T(title, 300) ?? Path.GetFileNameWithoutExtension(file.FileName), FileName = T(Path.GetFileName(file.FileName), 260) ?? stored,
            StoredName = stored, ContentType = T(file.ContentType, 120), Size = file.Length, Sha256 = sha, Kind = T(kind, 60), UploadedBy = Who,
        });
        await db.SaveChangesAsync();
        return Back("Document added. Only people granted this set (and Admins) can open it.", "docs");
    }

    public async Task<IActionResult> OnPostHideDocAsync(int docId, bool hide)
    {
        await db.HighlightDocs.Where(d => d.Id == docId && d.SetId == Id).ExecuteUpdateAsync(x => x.SetProperty(d => d.Hidden, hide));
        return Back(hide ? "Document hidden (the file is kept)." : "Document shown again.", "docs");
    }
}
