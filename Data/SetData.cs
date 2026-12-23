using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;

namespace OreBrain.Data;

// A highlight set's own data (kirklandgold.com import plan, stage A, 2026-12-23; Knowledge Base\2026-12-23-kirklandgold-import-plan.md).
// One SetDataset per upload or import: a kind (grid lines first; surveys, targets... in later stages), a label ("2021"), who may see it.
// Its shapes are SetFeatures. Only that set's granted logins (and Admins) ever get them: Services/SetData.cs.

public class SetDataset
{
    public int Id { get; set; }
    public int SetId { get; set; }
    [MaxLength(30)] public string Kind { get; set; } = "gridlines";   // SetData.Kinds
    [MaxLength(160)] public string Name { get; set; } = "";
    [MaxLength(60)] public string? Label { get; set; }                // "2021", "1994–96": a survey's year or version, shown beside the name
    [MaxLength(10)] public string Audience { get; set; } = "set";     // set = logins granted the set (and Admins); admin = Admins only
    [MaxLength(9)] public string Colour { get; set; } = "#ffffff";
    [MaxLength(400)] public string? Source { get; set; }              // where it came from, shown with it
    [MaxLength(260)] public string? FileName { get; set; }            // the uploaded file, kept in App_Data\set-data\{SetId}\
    [MaxLength(400)] public string? ReadNote { get; set; }            // how the file was read (format, coordinates)
    public int Count { get; set; }
    public double W { get; set; }
    public double S { get; set; }
    public double E { get; set; }
    public double N { get; set; }
    public bool Hidden { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    [MaxLength(256)] public string? CreatedBy { get; set; }
    public List<SetFeature> Features { get; set; } = [];
}

public class SetFeature
{
    public long Id { get; set; }
    public int DatasetId { get; set; }
    public SetDataset? Dataset { get; set; }
    [MaxLength(200)] public string? Name { get; set; }   // e.g. a grid line's "3400E"
    public Geometry Shape { get; set; } = null!;         // geometry, WGS84 lon/lat (lines need no ring rules)
    public string? Props { get; set; }                   // the file's other attributes, JSON
}

public static class SetDataModel
{
    public static void Configure(ModelBuilder b)
    {
        b.Entity<SetDataset>().HasIndex(x => x.SetId);
        b.Entity<SetFeature>(e =>
        {
            e.Property(x => x.Shape).HasColumnType("geometry");
            e.HasIndex(x => x.DatasetId);
            e.HasOne(x => x.Dataset).WithMany(d => d.Features).HasForeignKey(x => x.DatasetId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}
