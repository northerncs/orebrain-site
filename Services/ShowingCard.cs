using Microsoft.EntityFrameworkCore;
using OreBrain.Data;

namespace OreBrain.Services;

/// <summary>The card for one mine or showing (MDI), on /map and /map/3d: the record itself plus what the public record shows around it,
/// all from tables already loaded (no outside call). Who holds the ground is asked separately, live (/api/geo/holders/at).</summary>
public static class ShowingCard
{
    const double Near = 500;   // metres: the same "nearby" as the heat map's drilling and the "never drilled" rule

    public static void Map(WebApplication app)
    {
        app.MapGet("/api/geo/mdi/{id}", async (string id, AppDbContext db, CancellationToken ct) =>
        {
            if (await db.MdiOccurrences.AsNoTracking().FirstOrDefaultAsync(x => x.MdiId == id, ct) is not { } m) return Results.NotFound();
            double dLat = Near / 111200.0, dLon = Near / (111320.0 * Math.Cos(m.Lat * Math.PI / 180));

            // drill holes: a box by the indexed columns, then the true distance here
            var holes = (await db.DrillHoles.AsNoTracking()
                    .Where(h => h.Lat >= m.Lat - dLat && h.Lat <= m.Lat + dLat && h.Lon >= m.Lon - dLon && h.Lon <= m.Lon + dLon)
                    .Select(h => new { h.Lat, h.Lon, h.Year, h.LengthM, h.Company }).ToListAsync(ct))
                .Where(h => Metres(m.Lat, m.Lon, h.Lat, h.Lon) <= Near).ToList();
            var firms = holes.Select(h => PublicGeo.Firms(h.Company)).Where(f => f is not null).GroupBy(f => f!)
                .OrderByDescending(g => g.Count()).Take(3).Select(g => g.Key).ToList();

            // assessment files whose work area comes within 500 m (box first, then the outline itself)
            var files = await db.AssessmentFiles.FromSqlInterpolated($@"SELECT * FROM AssessmentFiles
                    WHERE MinLat <= {m.Lat + dLat} AND MaxLat >= {m.Lat - dLat} AND MinLon <= {m.Lon + dLon} AND MaxLon >= {m.Lon - dLon}
                      AND (Shape IS NULL OR Shape.STDistance(geography::Point({m.Lat}, {m.Lon}, 4326)) <= {Near})")
                .AsNoTracking().Select(a => new { a.TechId, a.YearFrom, a.YearTo, a.WorkType, a.PerformedFor, a.InfoLink }).ToListAsync(ct);
            var recent = files.OrderByDescending(a => a.YearTo ?? a.YearFrom ?? 0).Take(5)
                .Select(a => new { a.TechId, year = a.YearTo ?? a.YearFrom, work = a.WorkType, forWho = PublicGeo.Firms(a.PerformedFor), a.InfoLink });

            return Results.Json(new
            {
                id = m.MdiId, name = m.Name, otherNames = OtherNames(m.Name, m.AllNames), status = m.Status, kind = m.Class,
                primary = m.Primary, secondary = m.Secondary, township = m.Township, district = m.District, link = m.InfoLink,
                holes = new
                {
                    count = holes.Count, first = holes.Min(h => h.Year), last = holes.Max(h => h.Year),
                    deepest = holes.Max(h => h.LengthM) is { } d ? Math.Round(d) : (double?)null, firms,
                },
                reports = new { count = files.Count, first = files.Min(a => a.YearFrom ?? a.YearTo), last = files.Max(a => a.YearTo ?? a.YearFrom), recent },
            });
        }).RequireAuthorization("DataRoom");
    }

    static List<string> OtherNames(string? name, string? all) =>
        (all ?? "").Split([',', ';', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(x => !string.Equals(x, name, StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).Take(6).ToList();

    static double Metres(double lat1, double lon1, double lat2, double lon2)
    {
        double y = (lat2 - lat1) * 111200, x = (lon2 - lon1) * 111320 * Math.Cos((lat1 + lat2) / 2 * Math.PI / 180);
        return Math.Sqrt(x * x + y * y);
    }
}
