using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using OreBrain.Data;
using OreBrain.Services;

namespace OreBrain.Pages.Admin;

/// <summary>Admin › Highlight sets › {set} › Set check (2026-12-25, Graham: "Build set check"): what may be missing or stale in ANY set,
/// from our nightly copy of the claim list (Services/SetCheck.cs). Nothing changes until an Admin presses Add or Ignore on a line.</summary>
public class SetCheckModel(AppDbContext db, IWebHostEnvironment env) : PageModel
{
    [FromRoute] public int Id { get; set; }
    [TempData] public string? Flash { get; set; }
    public HighlightSet? Set { get; private set; }
    public List<HighlightProperty> Props { get; private set; } = [];
    public SetCheck.Result? R { get; private set; }

    public async Task<IActionResult> OnGetAsync()
    {
        Set = await db.HighlightSets.AsNoTracking().FirstOrDefaultAsync(s => s.Id == Id);
        if (Set is null) return NotFound();
        Props = await db.HighlightProperties.AsNoTracking().Where(p => p.SetId == Id).OrderBy(p => p.IsNeighbour).ThenBy(p => p.SortOrder).ToListAsync();
        R = await SetCheck.RunAsync(db, env, Id, HttpContext.RequestAborted);
        return Page();
    }

    IActionResult Back(string msg, string frag) { Flash = msg; return RedirectToPage(null, null, new { id = Id }, frag); }

    async Task<SetCheck.Group?> FindAsync(string key)
    {
        var r = await SetCheck.RunAsync(db, env, Id, HttpContext.RequestAborted);
        return r.Same.Concat(r.Partners).Concat(r.Inside).FirstOrDefault(g => g.Key == key);
    }

    /// <summary>A group as a new property (own ground) or a neighbour to watch. Its outline is drawn by the set page's "Refresh from MLAS".</summary>
    public async Task<IActionResult> OnPostAddNewAsync(string key, bool neighbour, string? name)
    {
        if (await db.HighlightSets.FindAsync(Id) is null) return NotFound();
        if (await FindAsync(key) is not { } g || g.Ids.Count == 0) return Back("That line has changed since the page loaded; nothing added.", "same");
        var order = await db.HighlightProperties.Where(p => p.SetId == Id).Select(p => (int?)p.SortOrder).MaxAsync() ?? 0;
        var p = new HighlightProperty
        {
            SetId = Id, IsNeighbour = neighbour, Confirmed = false, SortOrder = order + 1,
            Name = string.IsNullOrWhiteSpace(name) ? (g.Person ? "Private holder" : g.Holder) + (g.Town.Length > 0 ? " – " + g.Town : "") : name.Trim()[..Math.Min(name.Trim().Length, 160)],
            Operator = g.Person ? null : g.Holder[..Math.Min(g.Holder.Length, 160)],
            Area = g.Town.Length > 0 ? g.Town[..Math.Min(g.Town.Length, 160)] : null,
            SourceNote = $"Added by Set check {SetCheck.Today}: {g.Count} pieces, {g.Ha:N0} ha ({g.Why}). From our copy of the province's claim list; check before confirming.",
            Claims = g.Ids.Select(SetCheck.ClaimOf).ToList(),
        };
        db.HighlightProperties.Add(p);
        await db.SaveChangesAsync();
        return Back($"Added \"{p.Name}\" as {(neighbour ? "a neighbour to watch" : "own ground")} with {g.Count} pieces (unconfirmed). Press Refresh from MLAS on the set page to draw its outline.", g.Kind);
    }

    /// <summary>A group's pieces added to an existing property of this set.</summary>
    public async Task<IActionResult> OnPostAddToAsync(string key, int propId)
    {
        var p = await db.HighlightProperties.Include(x => x.Claims).FirstOrDefaultAsync(x => x.Id == propId && x.SetId == Id);
        if (p is null) return NotFound();
        if (await FindAsync(key) is not { } g) return Back("That line has changed since the page loaded; nothing added.", "same");
        var have = p.Claims.Select(c => Mlas.IdOf(c.Kind, c.Number)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var add = g.Ids.Where(i => !have.Contains(i)).Select(SetCheck.ClaimOf).ToList();
        p.Claims.AddRange(add);
        var note = ((p.SourceNote ?? "") + $" | Set check {SetCheck.Today}: +{add.Count} pieces ({g.Holder}, {g.Town}).").Trim(' ', '|');
        p.SourceNote = note.Length > 1000 ? note[^1000..] : note;
        await db.SaveChangesAsync();
        return Back($"Added {add.Count} pieces to \"{p.Name}\". Press Refresh from MLAS on the set page to redraw its outline.", g.Kind);
    }

    public IActionResult OnPostIgnore(string key, bool undo, string frag)
    {
        var s = SetCheck.Ignored(env, Id);
        if (undo) s.Remove(key); else s.Add(key);
        SetCheck.SaveIgnored(env, Id, s);
        return Back(undo ? "Shown again." : "Ignored for this set (it stays under \"Ignored\" at the foot of the list).", frag);
    }
}
