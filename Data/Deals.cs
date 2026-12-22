using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;

namespace OreBrain.Data;

// The deal filter (ore-brain-plan.md §2 step 5, built 2026-12-18): hot heat-map ground joined to who holds it. Public data only. The rows are
// the same for every highlight set; nearness to a set's ground and the final rank are worked out when the list is asked for (Services/Deals.cs).

/// <summary>One build of the deal list: which heat map it used, when MLAS was read, and what was left out.</summary>
public class DealRun
{
    public int Id { get; set; }
    public int ProspectRunId { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public bool Current { get; set; }
    [MaxLength(2000)] public string? Note { get; set; }
}

/// <summary>A block of touching hot cells that is all open ground, or all held by the same holder.</summary>
public class DealTarget
{
    public int Id { get; set; }
    public int RunId { get; set; }
    public bool Open { get; set; }                                   // true = the province lists it as available to stake
    [MaxLength(200)] public string? Clients { get; set; }            // MLAS client numbers, comma separated (null = open)
    [MaxLength(400)] public string? Holder { get; set; }             // companies only; a person is "an individual"
    public int HolderPieces { get; set; }                            // how many tenure pieces the (largest) holder has in all Ontario
    public int Cells { get; set; }
    public double Ha { get; set; }                                   // the hot part only, not the whole claim block
    public double HeatPct { get; set; }                              // mean rank of its best four cells (0-100)
    public double GeoPct { get; set; }                               // mean rank of its cells on geology alone
    public string Pieces { get; set; } = "[]";                       // JSON [{id,kind,due}]: claims, leases…, or grid cells when open
    [MaxLength(400)] public string? Flags { get; set; }              // things to check, separated by |
    [MaxLength(80)] public string? Township { get; set; }
    public double Lat { get; set; }
    public double Lon { get; set; }
    public Geometry? Shape { get; set; }
}

public static class DealModel
{
    public static void Configure(ModelBuilder b) => b.Entity<DealTarget>(e =>
    {
        e.Property(x => x.Shape).HasColumnType("geography");
        e.HasIndex(x => x.RunId);
    });
}
