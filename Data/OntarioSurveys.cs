using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace OreBrain.Data;

/// <summary>
/// A survey found in a filed assessment report (Ontario layer, public: Graham 2026-12-24, "If the information is in the assessment credits it's public,
/// so put it in the Ontario layers"). One row per report and survey kind, from Tools/ReadReports/find_surveys.py (free text pass, no AI) + load_surveys.py.
/// Where = the report's work area in AssessmentFiles (join on TechId). Every value has its file + page in Detail (JSON), so it can be checked.
/// A client's own surveys stay in SetDatasets (their set only).
/// </summary>
[Index(nameof(TechId)), Index(nameof(Kind))]
public class OntarioSurvey
{
    public int Id { get; set; }
    [Required, MaxLength(20)] public string TechId { get; set; } = "";
    [Required, MaxLength(30)] public string Kind { get; set; } = "";        // magnetics, vlf, em, ip, ... air-magnetics, grid, soil-till (find_surveys.py CODES/K)
    public bool Airborne { get; set; }
    [MaxLength(10)] public string Source { get; set; } = "";               // listed (province's work type) / text (PDF only) / both
    public int? Year { get; set; }                                         // AssessmentFiles.YearTo
    [MaxLength(200)] public string? Instruments { get; set; }
    [MaxLength(200)] public string? Contractors { get; set; }
    public double? LineSpacingM { get; set; }
    public double? StationSpacingM { get; set; }
    public double? LineKm { get; set; }
    public bool HasGridTie { get; set; }
    public int ReadingPages { get; set; }                                  // pages that look like reading tables
    public int ReadingPagesUtm { get; set; }                               // ... of them with UTM points
    public int MapPages { get; set; }
    public bool HasDigitalData { get; set; }                               // report mentions a Geosoft database / XYZ / data disk
    public string? Detail { get; set; }                                    // the script's row as JSON (cites, printed values, page lists)
    [MaxLength(30)] public string? Run { get; set; }
}
