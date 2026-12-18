using System.ComponentModel.DataAnnotations;

namespace OreBrain.Data;

/// <summary>A public report that has been read (Tools/ReadReports). TechId = AssessmentFile.TechId.</summary>
public class SourceDoc
{
    public int Id { get; set; }
    [MaxLength(40)] public string TechId { get; set; } = "";
    [MaxLength(10)] public string? Kind { get; set; }      // scan / text / mixed
    public int Pages { get; set; }
    public bool IsTest { get; set; }
    public DateTime CreatedUtc { get; set; }
}

public class SourcePage
{
    public long Id { get; set; }
    public int SourceDocId { get; set; }
    public SourceDoc SourceDoc { get; set; } = null!;
    public int PageNo { get; set; }                        // PDF page, first = 1
    public string? Text { get; set; }
}

/// <summary>One thing read from one page: a hole, assay, rock, coordinate or the summary. Always has its page; IsTest rows never reach a visitor.</summary>
public class Fact
{
    public long Id { get; set; }
    public int SourceDocId { get; set; }
    public SourceDoc SourceDoc { get; set; } = null!;
    public int PageNo { get; set; }
    [MaxLength(20)] public string Kind { get; set; } = "";
    [MaxLength(200)] public string? Name { get; set; }
    public string Data { get; set; } = "";                 // JSON as read, numbers and units as printed
    [MaxLength(10)] public string? Confidence { get; set; }
    [MaxLength(40)] public string Model { get; set; } = "";
    [MaxLength(40)] public string Run { get; set; } = "";
    public bool IsTest { get; set; }
    public DateTime CreatedUtc { get; set; }
}
