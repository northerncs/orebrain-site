using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace OreBrain.Data;

/// <summary>Loads the demo highlight sets from Data/Seed/highlight-sets.json - only when the HighlightSets table is empty, so
/// Admin › Highlight sets owns them after the first start. Every row comes in as unconfirmed unless the file says otherwise.</summary>
public static class HighlightSeed
{
    record PropSeed(string Name, string? Operator, string? Ticker, string? Commodity, string? Stage, string? Area, string? Blurb,
        bool IsNeighbour, bool Confirmed, string? SourceNote, string? MlasClient, string? MlasTownships, double? MlasNearKm, string? Claims);
    record SetSeed(string Slug, string Name, string? Client, string? Blurb, string? LogoText, string? ColourMain, string? ColourAccent,
        string? ColourNeighbour, string? Visibility, bool IsDefault, bool Confirmed, string? Note, List<PropSeed>? Properties);
    record FileSeed(List<SetSeed> Sets);

    public static async Task RunAsync(AppDbContext db, IWebHostEnvironment env)
    {
        if (await db.HighlightSets.AnyAsync()) return;
        var path = Path.Combine(env.ContentRootPath, "Data", "Seed", "highlight-sets.json");
        if (!File.Exists(path)) return;
        var file = JsonSerializer.Deserialize<FileSeed>(await File.ReadAllTextAsync(path),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip });
        if (file?.Sets is not { Count: > 0 }) return;
        var order = 0;
        foreach (var s in file.Sets)
        {
            var set = new HighlightSet
            {
                Slug = s.Slug, Name = s.Name, Client = s.Client, Blurb = s.Blurb, LogoText = s.LogoText,
                ColourMain = s.ColourMain ?? "#16232f", ColourAccent = s.ColourAccent ?? "#d9a441", ColourNeighbour = s.ColourNeighbour ?? "#3d8bd9",
                Visibility = Enum.TryParse<SetVisibility>(s.Visibility, true, out var v) ? v : SetVisibility.Granted,
                IsDefault = s.IsDefault, Confirmed = s.Confirmed, Note = s.Note, SortOrder = order += 10,
            };
            var po = 0;
            foreach (var p in s.Properties ?? [])
                set.Properties.Add(new HighlightProperty
                {
                    Name = p.Name, Operator = p.Operator, Ticker = p.Ticker, Commodity = p.Commodity, Stage = p.Stage, Area = p.Area,
                    Blurb = p.Blurb, IsNeighbour = p.IsNeighbour, Confirmed = p.Confirmed, SourceNote = p.SourceNote, SortOrder = po += 10,
                    MlasClient = p.MlasClient, MlasTownships = p.MlasTownships, MlasNearKm = p.MlasNearKm,
                    Claims = OreBrain.Services.HighlightSets.ParseClaims(p.Claims),
                });
            db.HighlightSets.Add(set);
        }
        await db.SaveChangesAsync();
    }
}
