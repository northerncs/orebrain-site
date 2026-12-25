using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Simplify;
using OreBrain.Data;

namespace OreBrain.Services;

/// <summary>
/// Ontario surveys layer (2026-12-24, Graham: public filed work goes in the Ontario layers; clients keep adding their own data in their set).
/// Rows come from Tools/ReadReports/find_surveys.py + load_surveys.py (free text pass, no AI): table OntarioSurveys, one row per report and survey kind.
/// /api/surveys?bbox&amp;z&amp;kinds= = the reports' work areas (AssessmentFiles.Shape) that hold a survey of those kinds, zoom 9+.
/// /api/surveys/{techId} = the card: each survey with instruments, contractor, spacing, line-km, grid tie, reading / map pages, each with its page.
/// Drawn by wwwroot/assets/ob-surveys.js (/map, Surveys menu).
/// </summary>
public static class OntarioSurveys
{
    public static readonly (string Key, string Label, string Colour)[] Kinds =
    {
        ("magnetics", "Ground magnetics", "#e53935"), ("vlf", "VLF-EM", "#8e24aa"), ("em", "EM (MaxMin, pulse, beep mat)", "#d81b60"),
        ("ip", "IP / resistivity", "#00acc1"), ("resistivity", "Resistivity", "#00838f"), ("self-potential", "Self-potential", "#6d4c41"),
        ("gravity", "Gravity", "#546e7a"), ("radiometric", "Radiometric", "#fdd835"), ("seismic", "Seismic", "#795548"),
        ("magnetotelluric", "Magnetotelluric", "#5e35b1"), ("downhole-geophysics", "Down-hole geophysics", "#ad1457"),
        ("air-magnetics", "Airborne magnetics", "#ff7043"), ("air-em", "Airborne EM", "#f06292"), ("air-vlf", "Airborne VLF", "#ba68c8"),
        ("air-radiometric", "Airborne radiometric", "#fff176"), ("air-gravity", "Airborne gravity", "#90a4ae"), ("lidar", "LiDAR", "#9e9e9e"),
        ("soil-till", "Soil / till sampling", "#fb8c00"), ("mmi", "MMI / enzyme leach", "#ef6c00"), ("sediment", "Lake / stream sediment", "#26a69a"),
        ("biogeochem", "Biogeochemical", "#7cb342"), ("grid", "Cut grid (line cutting)", "#ffffff"),
    };

    record Row(string Kind, bool Readings, bool Tie, bool Digital);
    static Dictionary<string, List<Row>>? cache; static DateTime cacheAt;
    static readonly SemaphoreSlim gate = new(1, 1);
    /// <summary>Every survey's kind and flags by report (about 56,000 small rows), kept 10 minutes: a SQL join with the work areas timed out.</summary>
    static async Task<Dictionary<string, List<Row>>> SummaryAsync(AppDbContext db)
    {
        if (cache is not null && DateTime.UtcNow - cacheAt < TimeSpan.FromMinutes(10)) return cache;
        await gate.WaitAsync();
        try
        {
            if (cache is not null && DateTime.UtcNow - cacheAt < TimeSpan.FromMinutes(10)) return cache;
            var rows = await db.OntarioSurveys.AsNoTracking().Select(x => new { x.TechId, x.Kind, x.ReadingPages, x.HasGridTie, x.HasDigitalData }).ToListAsync();
            cache = rows.GroupBy(x => x.TechId).ToDictionary(g => g.Key, g => g.Select(x => new Row(x.Kind, x.ReadingPages > 0, x.HasGridTie, x.HasDigitalData)).ToList());
            cacheAt = DateTime.UtcNow; return cache;
        }
        finally { gate.Release(); }
    }

    public static void Map(WebApplication app)
    {
        app.MapGet("/api/surveys/kinds", async (AppDbContext db) =>
        {
            var n = await db.OntarioSurveys.AsNoTracking().GroupBy(s => s.Kind).Select(g => new { g.Key, n = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.n);
            return Results.Json(Kinds.Select(k => new { key = k.Key, label = k.Label, colour = k.Colour, n = n.GetValueOrDefault(k.Key) }));
        }).RequireAuthorization("DataRoom");

        app.MapGet("/api/surveys", async (string? bbox, int? z, string? kinds, string? need, AppDbContext db, HttpContext h) =>
        {
            var b = (bbox ?? "").Split(',').Select(v => double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : double.NaN).ToArray();
            if (b.Length != 4 || b.Any(double.IsNaN)) return Results.BadRequest("bbox=w,s,e,n");
            int zz = z ?? 6;
            if (zz < 9) return Results.Text("{\"type\":\"FeatureCollection\",\"features\":[],\"zoom\":true}", "application/json");
            double w = b[0], s = b[1], e = b[2], no = b[3], maxSpan = (e - w) * 1.5, px = 360.0 / (256 * Math.Pow(2, zz));
            var ks = (kinds ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet();
            var all = await SummaryAsync(db);
            bool Keep(Row x) => (ks.Count == 0 || ks.Contains(x.Kind)) && need switch { "readings" => x.Readings, "tie" => x.Tie, "digital" => x.Digital, _ => true };
            // the work areas in view first (cheap, no shapes), then only the ones holding a wanted survey get their shape
            var inBox = await db.AssessmentFiles.AsNoTracking()
                .Where(a => a.MinLon <= e && a.MaxLon >= w && a.MinLat <= no && a.MaxLat >= s && a.MaxLon - a.MinLon <= maxSpan)
                .Select(a => new { a.Id, a.TechId, a.YearTo }).ToListAsync();
            var kindsOf = new Dictionary<string, string[]>();
            foreach (var a in inBox)
                if (all.TryGetValue(a.TechId, out var list)) { var k = list.Where(Keep).Select(x => x.Kind).Distinct().ToArray(); if (k.Length > 0) kindsOf[a.TechId] = k; }
            var pick = inBox.Where(a => kindsOf.ContainsKey(a.TechId)).OrderByDescending(a => a.YearTo).Take(2500).ToList();
            var pickIds = pick.Select(a => a.Id).ToList();
            var shapes = await db.AssessmentFiles.AsNoTracking().Where(a => pickIds.Contains(a.Id) && a.Shape != null).Select(a => new { a.Id, a.Shape }).ToDictionaryAsync(a => a.Id, a => a.Shape);
            var rows = pick.Where(a => shapes.ContainsKey(a.Id)).Select(a => new { a.TechId, a.YearTo, Shape = shapes[a.Id] }).ToList();
            var sb = new StringBuilder("{\"type\":\"FeatureCollection\",\"features\":["); int n = 0;
            foreach (var r in rows)
            {
                var c = PublicGeo.Coords(TopologyPreservingSimplifier.Simplify(r.Shape!, px * 0.8));
                if (c.Length == 0) continue;
                if (n++ > 0) sb.Append(',');
                sb.Append("{\"type\":\"Feature\",\"properties\":").Append(JsonSerializer.Serialize(new { id = r.TechId, y = r.YearTo, k = kindsOf.GetValueOrDefault(r.TechId) ?? [] }))
                  .Append(",\"geometry\":").Append(c).Append('}');
            }
            sb.Append("],\"capped\":").Append(n >= 2500 ? "true" : "false").Append('}');
            h.Response.Headers.CacheControl = "private, max-age=600";
            return Results.Text(sb.ToString(), "application/json");
        }).RequireAuthorization("DataRoom");

        app.MapGet("/api/surveys/{techId}", async (string techId, AppDbContext db) =>
        {
            var a = await db.AssessmentFiles.AsNoTracking().Where(x => x.TechId == techId)
                .Select(x => new { x.TechId, x.Property, x.Township, x.YearFrom, x.YearTo, x.PerformedFor, x.WorkType }).FirstOrDefaultAsync();
            if (a is null) return Results.NotFound();
            var rows = await db.OntarioSurveys.AsNoTracking().Where(x => x.TechId == techId).OrderBy(x => x.Kind).Select(x => x.Detail).ToListAsync();
            var surveys = rows.Where(d => d != null).Select(d => JsonDocument.Parse(d!).RootElement).ToList();
            return Results.Json(new { a.TechId, a.Property, a.Township, a.YearFrom, a.YearTo, performedFor = PublicGeo.Who(a.PerformedFor), a.WorkType,
                                      labels = Kinds.ToDictionary(k => k.Key, k => k.Label), surveys });
        }).RequireAuthorization("DataRoom");
    }
}
