using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;

namespace OreBrain.Data;

// Property packs (2026-12-23, Knowledge Base\2026-12-23-property-packs-plan.md; Graham: "every property as much detail as kirkland gold"):
// Group > Company > Property > Block. A Company is a registered claim holder (MLAS client number) from the holder map; a Property is a
// named project worked as one unit (usually contiguous, not always: its blocks may have gaps); a Block is one touching piece of ground.
// Auto properties come from the holder map (a company's blocks within ~500 m joined); highlight-set properties come in as Source "set".
// Hand edits set Locked, so a rebuild leaves them alone. The pack fields are counts of public data inside the outline, and the badge.

/// <summary>A family of companies (e.g. Ore Group: Orecap and the companies round it). Typed in Admin.</summary>
public class PropertyGroup
{
    public int Id { get; set; }
    [Required, MaxLength(120)] public string Name { get; set; } = "";
    [MaxLength(1000)] public string? Note { get; set; }
}

/// <summary>A registered claim holder. People are never companies here: private holders are left out (project rule).</summary>
public class Company
{
    public int Id { get; set; }
    [MaxLength(20)] public string? MlasClient { get; set; }                   // null for a company known only from a highlight set
    [Required, MaxLength(200)] public string Name { get; set; } = "";
    [MaxLength(20)] public string Type { get; set; } = "company";             // company / number (MLAS gives only its number)
    public int? GroupId { get; set; }
    public PropertyGroup? Group { get; set; }
    [MaxLength(20)] public string? Ticker { get; set; }
    [MaxLength(300)] public string? Website { get; set; }
    public double Ha { get; set; }
    public int Pieces { get; set; }
    public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>A property: the unit with its own viewer and pack.</summary>
public class OreProperty
{
    public int Id { get; set; }
    [Required, MaxLength(140)] public string Slug { get; set; } = "";
    [Required, MaxLength(200)] public string Name { get; set; } = "";
    [MaxLength(10)] public string NameFrom { get; set; } = "auto";            // auto / hand / set
    [MaxLength(10)] public string Source { get; set; } = "holder";            // holder (holder map) / set (a highlight set's property)
    public int? CompanyId { get; set; }                                       // the holder on the register
    public Company? Company { get; set; }
    [MaxLength(160)] public string? Operator { get; set; }                    // who explores it, when not the holder (option, JV)
    [MaxLength(300)] public string? Townships { get; set; }
    public int? HighlightPropertyId { get; set; }
    public bool Locked { get; set; }                                          // hand-edited or from a set: a rebuild leaves it
    [MaxLength(4000)] public string? Claims { get; set; }                     // hand override (Admin › Properties › Edit): the claim / lease / patent numbers that make the outline
    public Geometry? Outline { get; set; }
    public double Lat { get; set; }
    public double Lon { get; set; }
    public double Ha { get; set; }
    public int BlockCount { get; set; }
    // the pack: public data inside the outline (Services/PropertyPacks.cs), and the honest badge
    public DateTime? PackUtc { get; set; }
    public int Holes { get; set; }
    public int HolePaths { get; set; }                                        // holes with length, dip and bearing (drawn in 3D)
    public int AssayRows { get; set; }                                        // assay rows read from the reports of those holes
    public int AssayRowsUnchecked { get; set; }                               // of which script / trial reads not yet checked (IsTest)
    public int Showings { get; set; }                                         // MDI occurrences
    public int Reports { get; set; }                                          // assessment files touching the ground
    [MaxLength(10)] public string? Detail { get; set; }                       // full / partial / map
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;
    public List<PropertyBlock> Blocks { get; set; } = [];
}

/// <summary>One touching piece of a property's ground.</summary>
public class PropertyBlock
{
    public int Id { get; set; }
    public int PropertyId { get; set; }
    public OreProperty? Property { get; set; }
    public Geometry? Outline { get; set; }
    public double Ha { get; set; }
    public double Lat { get; set; }
    public double Lon { get; set; }
}

public static class PropertyPackModel
{
    public static void Configure(ModelBuilder b)
    {
        b.Entity<Company>(e => { e.HasIndex(x => x.MlasClient).IsUnique().HasFilter("[MlasClient] IS NOT NULL"); e.HasIndex(x => x.Name); });
        b.Entity<OreProperty>(e =>
        {
            e.ToTable("Properties");
            e.HasIndex(x => x.Slug).IsUnique(); e.HasIndex(x => x.CompanyId); e.HasIndex(x => x.Source);
            e.Property(x => x.Outline).HasColumnType("geography");
            e.HasMany(x => x.Blocks).WithOne(x => x.Property).HasForeignKey(x => x.PropertyId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Company).WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.SetNull);
        });
        b.Entity<PropertyBlock>().Property(x => x.Outline).HasColumnType("geography");
    }
}
