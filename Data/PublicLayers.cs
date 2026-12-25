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
        b.Entity<ProspectCell>(e => { e.HasIndex(x => new { x.RunId, x.Col, x.Row }).IsUnique(); });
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

/// <summary>What the province's record page adds to an AssessmentFile (2026-12-22, for /reports): titles, authors, claim holders and the
/// province's own UTM point. Keyed by TechId in its own table, because reloading the AFRI layer empties AssessmentFiles.
/// Loaded by Tools/ReadReports/load_afri_records.py from fetch_afri_records.py's JSONL.</summary>
public class AssessmentRecord
{
    [Key, MaxLength(20)] public string TechId { get; set; } = "";
    [MaxLength(2000)] public string? Titles { get; set; }      // " | " between the report's PDFs' titles
    [MaxLength(1000)] public string? Authors { get; set; }     // "Name (Company); Name"
    [MaxLength(1000)] public string? Holders { get; set; }     // "; " between claim holders
    public int? UtmE { get; set; }
    public int? UtmN { get; set; }
    public int? UtmZone { get; set; }
    [MaxLength(10)] public string? UtmDatum { get; set; }
    public bool UtmFromCentre { get; set; }                     // true = worked out from the work area's centre (no point on the record page)
    [MaxLength(40)] public string? LandDistrict { get; set; }   // Nipissing, Timiskaming, Cochrane... (MLAS layer 22, work-area centre)
    public DateTime ReadUtc { get; set; }
}

/// <summary>One mining claim, lease, patent or licence as MLAS had it at the last build (2026-12-22, for /claims/search), with the township and
/// districts it sits in (MLAS layers 14, 16, 13, 22 by its inside point, since the claim layers carry none). People are never named: "Private holder".
/// Built by Services/ClaimSearch.cs (Admin › Public map layers); emptied and refilled each build.</summary>
[Index(nameof(TenureId)), Index(nameof(Township)), Index(nameof(Due)), Index(nameof(GeoDistrict), nameof(TenureId)), Index(nameof(LandDistrict), nameof(TenureId)),
 Index(nameof(Division), nameof(TenureId)), Index(nameof(Status), nameof(TenureId)), Index(nameof(Kind), nameof(Due)), Index(nameof(Lat), nameof(Lon))]
public class MlasClaim
{
    public int Id { get; set; }
    [Required, MaxLength(30)] public string TenureId { get; set; } = "";
    [Required, MaxLength(10)] public string Kind { get; set; } = "";      // claim / lease / patent / licence
    [MaxLength(60)] public string? Type { get; set; }                     // Single Cell Mining Claim, Mining Lease...
    [MaxLength(40)] public string? Status { get; set; }                   // claims only: Active, Pending forfeiture...
    [MaxLength(80)] public string? Rights { get; set; }                   // leases, patents, licences: Mining rights only / Surface and mining rights
    public DateTime? Issued { get; set; }
    public DateTime? Anniversary { get; set; }
    public DateTime? Due { get; set; }
    [MaxLength(600)] public string? Holders { get; set; }                 // "Name (75%); Private holder (25%)"
    [MaxLength(300)] public string? Clients { get; set; }                 // " 100 413247 " (spaces round each, for an exact match)
    public double? Ha { get; set; }
    public double Lat { get; set; }
    public double Lon { get; set; }
    [MaxLength(80)] public string? Township { get; set; }
    [MaxLength(40)] public string? GeoDistrict { get; set; }              // the province's resident geologist district: Kirkland Lake, Timmins...
    [MaxLength(40)] public string? LandDistrict { get; set; }             // Nipissing, Timiskaming, Cochrane...
    [MaxLength(40)] public string? Division { get; set; }                 // mining division: Larder Lake, Porcupine...
}

/// <summary>One build of the "where to look" heat map (first draft, 2026-12-18): the area, cell size, method, what it learned from and
/// how well it found deposits it was not shown (held-out check).</summary>
public class ProspectRun
{
    public int Id { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    [MaxLength(120)] public string Area { get; set; } = "";
    public double West { get; set; }
    public double South { get; set; }
    public double East { get; set; }
    public double North { get; set; }
    public double CellM { get; set; }
    public int Cols { get; set; }
    public int Rows { get; set; }
    public int Deposits { get; set; }
    [MaxLength(4000)] public string? Weights { get; set; }   // JSON: evidence class -> weight
    [MaxLength(2000)] public string? Check { get; set; }     // held-out result, plain words
    public bool Current { get; set; }
    /// <summary>Since 2026-12-25 (Abitibi run): per evidence piece, its classes in index order with their weights, JSON [{f, c:[label...], w:[weight...]}].
    /// A cell's <see cref="ProspectCell.Cls"/> indexes into it, so the reasons need not be stored per cell. Null on older runs (they keep Why).</summary>
    public string? Classes { get; set; }
    /// <summary>Whole-camp check (2026-12-25): each camp hidden in turn, weights learned outside it, where its mines rank. Plain words.</summary>
    [MaxLength(3000)] public string? CampCheck { get; set; }
}

/// <summary>One 250 m cell of a heat-map run: its score, its rank in the area, and why (the evidence that added or took away points).</summary>
public class ProspectCell
{
    public long Id { get; set; }
    public int RunId { get; set; }
    public int Col { get; set; }
    public int Row { get; set; }
    public double Lat { get; set; }
    public double Lon { get; set; }
    public double Score { get; set; }        // sum of weights (log-odds)
    public double Pct { get; set; }          // 0-100: share of the area that scores lower
    [MaxLength(1500)] public string Why { get; set; } = "";   // JSON [{f,c,w}]; "" on runs with Classes (read with Prospect.WhyOf)
    [MaxLength(40)] public string? Cls { get; set; }          // since 2026-12-25: class index per evidence piece, "3,0,1,2,0,1" (see ProspectRun.Classes)
}
