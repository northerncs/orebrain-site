using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;

namespace OreBrain.Data;

// The shared public base (ore-brain-plan.md §5): Ontario Geological Survey layers every set sees. Free public government data only,
// loaded by Services/PublicGeo.cs; each table's source (dataset, URL, date, licence) is a GeoSource row.

/// <summary>Where a public layer came from: dataset name, service URL and layer, when it was loaded, how many rows, licence.</summary>
public class GeoSource
{
    public int Id { get; set; }
    [Required, MaxLength(40)] public string Key { get; set; } = "";            // bedrock / faults / mdi
    [Required, MaxLength(200)] public string Name { get; set; } = "";
    [Required, MaxLength(400)] public string Url { get; set; } = "";
    [MaxLength(200)] public string? Publisher { get; set; }
    [MaxLength(200)] public string? Licence { get; set; }
    public DateTime? RetrievedUtc { get; set; }
    public int Rows { get; set; }
    [MaxLength(1000)] public string? Note { get; set; }
}

/// <summary>A bedrock geology polygon (OGS, Ontario-wide, about 1:250 000).</summary>
public class OgsBedrock
{
    [DatabaseGenerated(DatabaseGeneratedOption.None)] public int Id { get; set; }   // the service's OBJECTID
    [MaxLength(40)] public string? TypeAll { get; set; }
    [MaxLength(20)] public string? TypeP { get; set; }
    [MaxLength(200)] public string? UnitName { get; set; }
    [MaxLength(400)] public string? RockType { get; set; }
    [MaxLength(200)] public string? Strat { get; set; }
    [MaxLength(60)] public string? Eon { get; set; }
    [MaxLength(80)] public string? Era { get; set; }
    [MaxLength(100)] public string? Period { get; set; }
    [MaxLength(60)] public string? Province { get; set; }
    [MaxLength(20)] public string Group { get; set; } = "other";            // our colour group (Services/PublicGeo.GroupOf)
    public Geometry? Shape { get; set; }
}

/// <summary>A fault line (OGS).</summary>
public class OgsFault
{
    [DatabaseGenerated(DatabaseGeneratedOption.None)] public int Id { get; set; }
    [MaxLength(60)] public string? Feature { get; set; }
    [MaxLength(20)] public string? Type { get; set; }
    [MaxLength(120)] public string? Label { get; set; }
    public Geometry? Shape { get; set; }
}

/// <summary>A mine, deposit, prospect or occurrence from the Ontario Mineral Deposit Inventory (MDI).</summary>
public class MdiOccurrence
{
    [Key, MaxLength(20)] public string MdiId { get; set; } = "";
    [MaxLength(200)] public string? Name { get; set; }
    [MaxLength(1000)] public string? AllNames { get; set; }
    [MaxLength(60)] public string? Status { get; set; }
    [MaxLength(60)] public string? Class { get; set; }
    [MaxLength(300)] public string? Primary { get; set; }
    [MaxLength(300)] public string? Secondary { get; set; }
    [MaxLength(80)] public string? District { get; set; }
    [MaxLength(80)] public string? Township { get; set; }
    public double Lat { get; set; }
    public double Lon { get; set; }
    [MaxLength(300)] public string? InfoLink { get; set; }
    public Geometry? Shape { get; set; }
}

public static class PublicLayerModel
{
    public static void Configure(ModelBuilder b)
    {
        b.Entity<GeoSource>().HasIndex(s => s.Key).IsUnique();
        b.Entity<OgsBedrock>().Property(x => x.Shape).HasColumnType("geography");
        b.Entity<OgsFault>().Property(x => x.Shape).HasColumnType("geography");
        b.Entity<MdiOccurrence>(e =>
        {
            e.Property(x => x.Shape).HasColumnType("geography");
            e.HasIndex(x => x.Status);
        });
        b.Entity<DrillHole>(e => { e.Property(x => x.Shape).HasColumnType("geography"); e.HasIndex(x => new { x.Lon, x.Lat }); e.HasIndex(x => x.TechId); });
        b.Entity<AssessmentFile>(e =>
        {
            e.Property(x => x.Shape).HasColumnType("geography");
            e.HasIndex(x => x.TechId);
            e.HasIndex(x => new { x.MinLon, x.MaxLon, x.MinLat, x.MaxLat });
        });
    }
}

/// <summary>A drill-hole collar from the Ontario Drill Hole Database (OGS). Lat/Lon kept as columns for fast box queries.</summary>
public class DrillHole
{
    [DatabaseGenerated(DatabaseGeneratedOption.None)] public int Id { get; set; }   // HOLE_IDENT
    [MaxLength(20)] public string? TechId { get; set; }                               // the assessment file it came from
    [MaxLength(60)] public string? HoleType { get; set; }
    [MaxLength(60)] public string? CompanyHoleId { get; set; }
    [MaxLength(200)] public string? Company { get; set; }                             // as published; shown only when it reads as a company
    [MaxLength(200)] public string? Property { get; set; }
    public int? Year { get; set; }
    public double? LengthM { get; set; }
    public double? Azimuth { get; set; }
    public double? Dip { get; set; }
    [MaxLength(300)] public string? Elements { get; set; }
    [MaxLength(80)] public string? Township { get; set; }
    [MaxLength(80)] public string? District { get; set; }
    public double Lat { get; set; }
    public double Lon { get; set; }
    [MaxLength(300)] public string? InfoLink { get; set; }
    public Geometry? Shape { get; set; }
}

/// <summary>An assessment file's index record (AFRI, via the OGS "Technical File Area" layer): what work, for whom, when, where.
/// Metadata only - the report PDFs stay on the province's site.</summary>
public class AssessmentFile
{
    [DatabaseGenerated(DatabaseGeneratedOption.None)] public int Id { get; set; }   // the service's OBJECTID
    [Required, MaxLength(20)] public string TechId { get; set; } = "";
    [MaxLength(60)] public string? SubmissionType { get; set; }
    [MaxLength(300)] public string? PerformedFor { get; set; }
    [MaxLength(300)] public string? Property { get; set; }
    [MaxLength(80)] public string? Township { get; set; }
    [MaxLength(80)] public string? District { get; set; }
    public int? YearFrom { get; set; }
    public int? YearTo { get; set; }
    [MaxLength(300)] public string? Commodities { get; set; }
    [MaxLength(400)] public string? FileIds { get; set; }
    [MaxLength(1000)] public string? WorkType { get; set; }
    [MaxLength(200)] public string? WorkGroup { get; set; }
    [MaxLength(300)] public string? InfoLink { get; set; }
    public double MinLon { get; set; }
    public double MinLat { get; set; }
    public double MaxLon { get; set; }
    public double MaxLat { get; set; }
    public Geometry? Shape { get; set; }
}
