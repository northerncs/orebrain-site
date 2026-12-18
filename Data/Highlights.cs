using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;

namespace OreBrain.Data;

// Highlight sets (ore-brain-plan.md §3, built 2026-12-18): a client's named set of properties that glows on the map. A set is
// DATA, not code - a new client is new rows. A set's private documents are walled off: only logins granted that set (and Admins)
// ever see them, and they never feed another set or the shared model.

/// <summary>Who may open a set (its name, branding, properties, views). Documents always need a grant, whatever this says.</summary>
public enum SetVisibility { Granted = 0, AllSignedIn = 1 }

/// <summary>One client's set: name, client company, branding (logo placeholder + colours), contact and who can see it.</summary>
public class HighlightSet
{
    public int Id { get; set; }
    [Required, MaxLength(60)] public string Slug { get; set; } = "";          // short id used in the set switch (e.g. "ore-group")
    [Required, MaxLength(120)] public string Name { get; set; } = "";         // shown as the site name while the set is on
    [MaxLength(160)] public string? Client { get; set; }
    [MaxLength(2000)] public string? Blurb { get; set; }
    [MaxLength(8)] public string? LogoText { get; set; }                      // logo placeholder: 1-3 letters on the main colour
    [MaxLength(300)] public string? LogoPath { get; set; }                    // a real logo later (wwwroot path); null = LogoText
    [MaxLength(9)] public string ColourMain { get; set; } = "#16232f";        // header / dark colour
    [MaxLength(9)] public string ColourAccent { get; set; } = "#d9a441";      // buttons, glow on the map
    [MaxLength(9)] public string ColourNeighbour { get; set; } = "#3d8bd9";   // "neighbours to watch" on the map
    [MaxLength(300)] public string? Contact { get; set; }
    public SetVisibility Visibility { get; set; } = SetVisibility.Granted;
    public bool IsDefault { get; set; }                                       // the set a granted login starts on
    public bool Confirmed { get; set; }                                       // false = draft list, still to check with Graham / filings
    [MaxLength(2000)] public string? Note { get; set; }                       // admin-only note (sources, what to confirm)
    public int SortOrder { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;

    public List<HighlightProperty> Properties { get; set; } = [];
}

/// <summary>A property in a set (or a "neighbour to watch" next to it, drawn in the set's neighbour colour).</summary>
public class HighlightProperty
{
    public int Id { get; set; }
    public int SetId { get; set; }
    public HighlightSet? Set { get; set; }
    [Required, MaxLength(160)] public string Name { get; set; } = "";
    [MaxLength(160)] public string? Operator { get; set; }
    [MaxLength(20)] public string? Ticker { get; set; }
    [MaxLength(120)] public string? Commodity { get; set; }
    [MaxLength(60)] public string? Stage { get; set; }
    [MaxLength(160)] public string? Area { get; set; }                        // camp / district / township, in words
    [MaxLength(2000)] public string? Blurb { get; set; }
    public bool IsNeighbour { get; set; }                                     // true = neighbour to watch, not the client's ground
    public bool Confirmed { get; set; }
    [MaxLength(1000)] public string? SourceNote { get; set; }                 // where the facts came from / what to check
    /// <summary>The ground's outline (geography, WGS84). Null until the MLAS refresh builds it from the claim numbers.</summary>
    public Geometry? Outline { get; set; }
    public double? Lat { get; set; }                                          // rough centre for the map until the outline exists
    public double? Lon { get; set; }
    public int SortOrder { get; set; }

    public List<HighlightClaim> Claims { get; set; } = [];
}

/// <summary>A claim, lease or patent number the property's outline is built from (MLAS).</summary>
public class HighlightClaim
{
    public int Id { get; set; }
    public int PropertyId { get; set; }
    public HighlightProperty? Property { get; set; }
    [Required, MaxLength(40)] public string Number { get; set; } = "";
    [MaxLength(20)] public string Kind { get; set; } = "claim";              // claim / lease / patent
}

/// <summary>One of the client's own files - private to its set. Stored under App_Data\set-docs\{SetId}\ (never in wwwroot).</summary>
public class HighlightDoc
{
    public int Id { get; set; }
    public int SetId { get; set; }
    public HighlightSet? Set { get; set; }
    [Required, MaxLength(300)] public string Title { get; set; } = "";
    [Required, MaxLength(260)] public string FileName { get; set; } = "";     // the name it was uploaded with
    [Required, MaxLength(120)] public string StoredName { get; set; } = "";   // name on disk (sha + extension)
    [MaxLength(120)] public string? ContentType { get; set; }
    public long Size { get; set; }
    [MaxLength(64)] public string? Sha256 { get; set; }
    [MaxLength(60)] public string? Kind { get; set; }                         // report / assays / memo / leaflet ...
    public DateTime UploadedUtc { get; set; } = DateTime.UtcNow;
    [MaxLength(256)] public string? UploadedBy { get; set; }
    public bool Hidden { get; set; }                                          // "delete" = hide; the file stays
}

/// <summary>A saved camera view or demo tour stop for a set (like kirklandgold.com's saved views).</summary>
public class HighlightView
{
    public int Id { get; set; }
    public int SetId { get; set; }
    public HighlightSet? Set { get; set; }
    [Required, MaxLength(160)] public string Name { get; set; } = "";
    [MaxLength(4000)] public string? Query { get; set; }                     // the map's address part (camera, layers)
    public bool IsTourStop { get; set; }
    [MaxLength(2000)] public string? Text { get; set; }
    public int SortOrder { get; set; }
}

/// <summary>A login granted a set: sees it in the switch, and its private documents.</summary>
public class HighlightSetAccess
{
    public int SetId { get; set; }
    public HighlightSet? Set { get; set; }
    [MaxLength(450)] public string UserId { get; set; } = "";
    public DateTime GrantedUtc { get; set; } = DateTime.UtcNow;
    [MaxLength(256)] public string? GrantedBy { get; set; }
}

public static class HighlightModel
{
    public static void Configure(ModelBuilder b)
    {
        b.Entity<HighlightSet>(e =>
        {
            e.HasIndex(s => s.Slug).IsUnique();
            e.HasMany(s => s.Properties).WithOne(p => p.Set!).HasForeignKey(p => p.SetId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<HighlightProperty>(e =>
        {
            e.Property(p => p.Outline).HasColumnType("geography");
            e.HasIndex(p => new { p.SetId, p.SortOrder });
            e.HasMany(p => p.Claims).WithOne(c => c.Property!).HasForeignKey(c => c.PropertyId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<HighlightClaim>().HasIndex(c => new { c.PropertyId, c.Number }).IsUnique();
        b.Entity<HighlightDoc>(e =>
        {
            e.HasOne(d => d.Set).WithMany().HasForeignKey(d => d.SetId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(d => d.SetId);
        });
        b.Entity<HighlightView>().HasOne(v => v.Set).WithMany().HasForeignKey(v => v.SetId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<HighlightSetAccess>(e =>
        {
            e.HasKey(a => new { a.SetId, a.UserId });
            e.HasOne(a => a.Set).WithMany().HasForeignKey(a => a.SetId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Microsoft.AspNetCore.Identity.IdentityUser>().WithMany().HasForeignKey(a => a.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(a => a.UserId);
        });
    }
}
