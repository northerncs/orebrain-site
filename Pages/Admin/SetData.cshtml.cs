using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using OreBrain.Data;
using OreBrain.Services;

namespace OreBrain.Pages.Admin;

/// <summary>Admin › Highlight sets › {set} › Own map data (import plan stage A, 2026-12-23): upload a client's grid lines and other shapes,
/// set the label and who sees them, hide or delete. Reading the files: Services/SetData.cs.</summary>
[RequestSizeLimit(60_000_000)]
[RequestFormLimits(MultipartBodyLengthLimit = 60_000_000)]
public class SetDataModel(AppDbContext db, IWebHostEnvironment env) : PageModel
{
    [TempData] public string? Flash { get; set; }
    public HighlightSet? Set { get; private set; }
    public List<SetDataset> Rows { get; private set; } = [];
    public int Zone { get; private set; } = 17;
    public List<SetDataset> Mergeable { get; private set; } = [];

    async Task<bool> LoadAsync(int id)
    {
        Set = await db.HighlightSets.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id);
        if (Set is null) return false;
        Rows = await db.SetDatasets.AsNoTracking().Where(d => d.SetId == id).OrderBy(d => d.Kind).ThenBy(d => d.Name).ThenBy(d => d.Label).ToListAsync();
        // the zone the set's own ground is in, as the form's default
        var o = await db.HighlightProperties.AsNoTracking().Where(p => p.SetId == id && !p.IsNeighbour && p.Outline != null).Select(p => p.Outline!.InteriorPoint).FirstOrDefaultAsync();
        if (o is not null) Zone = Utm.ZoneOf(o.X);
        Mergeable = await SetData.MergeableAsync(db, id);
        return true;
    }

    public async Task<IActionResult> OnGetAsync(int id) => await LoadAsync(id) ? Page() : NotFound();

    // ---- stage F: sample files, and checking a file before it goes in (Services/SetDataGuide.cs)
    public SetData.CheckResult? Check { get; private set; }
    public string? CheckToken { get; private set; }
    public string? CheckFile { get; private set; }
    public (string Kind, string? Name, string? Label, string Audience, string Colour, string? Source, int Zone) Posted { get; private set; }

    /// <summary>A made-up file of that kind, placed on this set's own ground, to show the columns.</summary>
    public async Task<IActionResult> OnGetSampleAsync(int id, string kind)
    {
        if (!await LoadAsync(id) || !SetData.Guides.ContainsKey(kind)) return NotFound();
        var c = await db.HighlightProperties.AsNoTracking().Where(p => p.SetId == id && !p.IsNeighbour && p.Outline != null).Select(p => p.Outline!.InteriorPoint).FirstOrDefaultAsync();
        var (bytes, fileName, type) = SetData.Sample(kind, c?.Y ?? 48.15, c?.X ?? -80.0);
        return File(bytes, type, fileName);
    }

    /// <summary>Reads the file as Load would, saves nothing in the database, and shows what would go in. The file waits (up to 2 hours) so "Load it" needs no second upload.</summary>
    public async Task<IActionResult> OnPostCheckAsync(int id, IFormFile? file, string kind, string name, string? label, string audience, string colour, string? source, int zone, CancellationToken ct)
    {
        if (!await LoadAsync(id)) return NotFound();
        if (file is null || file.Length == 0) { Flash = "Pick a file first."; return RedirectToPage(new { id }); }
        var dir = SetData.Folder(env, id); Directory.CreateDirectory(dir);
        foreach (var old in Directory.GetFiles(dir, "check-*")) if (System.IO.File.GetLastWriteTimeUtc(old) < DateTime.UtcNow.AddHours(-2)) System.IO.File.Delete(old);
        var safe = System.Text.RegularExpressions.Regex.Replace(Path.GetFileName(file.FileName), @"[^\w.\-]+", "_");
        CheckToken = $"check-{Guid.NewGuid():N}__{safe}";
        var path = Path.Combine(dir, CheckToken);
        await using (var s = System.IO.File.Create(path)) await file.CopyToAsync(s, ct);
        Check = await SetData.CheckAsync(db, id, path, safe, kind, zone, ct);
        if (!Check.Ok) { System.IO.File.Delete(path); CheckToken = null; }
        CheckFile = file.FileName;
        Posted = (kind, name, label, audience, colour, source, zone);
        return Page();
    }

    public async Task<IActionResult> OnPostLoadCheckedAsync(int id, string token, string kind, string name, string? label, string audience, string colour, string? source, int zone, CancellationToken ct)
    {
        if (!await LoadAsync(id)) return NotFound();
        if (!System.Text.RegularExpressions.Regex.IsMatch(token ?? "", @"^check-[0-9a-f]{32}__[\w.\-]+$")) return BadRequest();
        var path = Path.Combine(SetData.Folder(env, id), token!);
        if (!System.IO.File.Exists(path)) { Flash = "That checked file is gone (kept 2 hours): pick it again."; return RedirectToPage(new { id }); }
        try
        {
            SetDataset d;
            await using (var s = System.IO.File.OpenRead(path))
            {
                var f = new FormFile(s, 0, s.Length, "file", token![(token.IndexOf("__") + 2)..]);
                d = await SetData.SaveAsync(db, env, id, f, kind, name, label, audience, colour, source, zone, User.Identity?.Name, ct);
            }
            Flash = $"Loaded \"{d.Name}{(d.Label is null ? "" : " " + d.Label)}\": {d.ReadNote}.";
        }
        catch (InvalidDataException ex) { Flash = "Not loaded: " + ex.Message; }
        System.IO.File.Delete(path);
        return RedirectToPage(new { id });
    }

    public async Task<IActionResult> OnPostUploadAsync(int id, IFormFile? file, string kind, string name, string? label, string audience, string colour, string? source, int zone, CancellationToken ct)
    {
        if (!await LoadAsync(id)) return NotFound();
        if (file is null || file.Length == 0) { Flash = "Pick a file first."; return RedirectToPage(new { id }); }
        try
        {
            var d = await SetData.SaveAsync(db, env, id, file, kind, name, label, audience, colour, source, zone, User.Identity?.Name, ct);
            Flash = $"Loaded \"{d.Name}{(d.Label is null ? "" : " " + d.Label)}\": {d.ReadNote}.";
        }
        catch (InvalidDataException ex) { Flash = "Not loaded: " + ex.Message; }
        return RedirectToPage(new { id });
    }

    /// <summary>Merge two or more readings surveys into a new picture beside them (stage C): each levelled to the first, then gridded together.</summary>
    // more photos into a photos dataset (a big set goes in as several uploads under the size limit; Services/SetDataPhotos.cs)
    public async Task<IActionResult> OnPostAddPhotosAsync(int id, int ds, IFormFile? file, int zone, CancellationToken ct)
    {
        if (!await LoadAsync(id)) return NotFound();
        if (file is null || file.Length == 0) { Flash = "Pick a file first."; return RedirectToPage(new { id }); }
        try { var d = await SetData.AddPhotosAsync(db, env, id, ds, file, zone, ct); Flash = $"Added to \"{d.Name}\": {d.ReadNote}."; }
        catch (InvalidDataException ex) { Flash = "Not added: " + ex.Message; }
        return RedirectToPage(new { id });
    }

    public async Task<IActionResult> OnPostMergeAsync(int id, int[] ids, string? name, string? label, CancellationToken ct)
    {
        if (!await LoadAsync(id)) return NotFound();
        try
        {
            var d = await SetData.MergeAsync(db, env, id, ids, name, label, User.Identity?.Name, ct);
            Flash = $"Merged into \"{d.Name} {d.Label}\" ({(d.Audience == "admin" ? "Admins only, like a source" : "this set's logins")}): {d.ReadNote}.";
        }
        catch (InvalidDataException ex) { Flash = "Not merged: " + ex.Message; }
        return RedirectToPage(new { id });
    }

    public async Task<IActionResult> OnPostEditAsync(int id, int ds, string name, string? label, string audience, string colour, string? source, bool hidden)
    {
        var d = await db.SetDatasets.FirstOrDefaultAsync(x => x.Id == ds && x.SetId == id);
        if (d is null) return NotFound();
        d.Name = string.IsNullOrWhiteSpace(name) ? d.Name : name.Trim(); d.Label = string.IsNullOrWhiteSpace(label) ? null : label.Trim();
        d.Audience = audience == "admin" ? "admin" : "set"; d.Colour = HighlightSets.CleanColour(colour) ?? d.Colour;
        d.Source = string.IsNullOrWhiteSpace(source) ? null : source.Trim(); d.Hidden = hidden;
        await db.SaveChangesAsync();
        Flash = $"Saved \"{d.Name}\".";
        return RedirectToPage(new { id });
    }

    public async Task<IActionResult> OnPostDeleteAsync(int id, int ds)
    {
        var d = await db.SetDatasets.FirstOrDefaultAsync(x => x.Id == ds && x.SetId == id);
        if (d is null) return NotFound();
        await db.SetFeatures.Where(f => f.DatasetId == ds).ExecuteDeleteAsync();
        db.SetDatasets.Remove(d); await db.SaveChangesAsync();
        if (d.FileName is not null) { var f = Path.Combine(SetData.Folder(env, id), d.FileName); if (System.IO.File.Exists(f)) System.IO.File.Delete(f); }
        var dir = SetData.Folder(env, id);   // a survey picture's image too
        if (Directory.Exists(dir)) foreach (var img in Directory.GetFiles(dir, $"{d.Id}-image.*").Concat(Directory.GetFiles(dir, $"{d.Id}-shell-*.bin")).Concat(Directory.GetFiles(dir, $"{d.Id}-slice-*")).Concat(Directory.GetFiles(dir, $"{d.Id}-photo-*")).Concat(Directory.GetFiles(dir, $"{d.Id}-add-*"))) System.IO.File.Delete(img);
        Flash = $"Deleted \"{d.Name}\" and its file.";
        return RedirectToPage(new { id });
    }
}
