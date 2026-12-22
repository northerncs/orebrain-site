using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using NetTopologySuite;
using NetTopologySuite.Geometries;

namespace OreBrain.Services;

/// <summary>
/// Open ground for the claims layer on /map ("Likely open ground" filter, ob-claims.js; first built for the old /claims page, 2026-12-22; after kirklandgold.com's "Can you list open / stakeable land as well?"):
/// the provincial grid cells MLAS itself marks Available (layer 0, CELL_STATUS_CODE 'A') in the map's view, each with its township
/// (layer 14). Asked live, never stored: all of Ontario has millions of cells, so only a camp-sized box is answered (about 40 x 40 km),
/// and the answer is kept 30 minutes. "Likely open": cells change daily, so the page says to check MLAS before staking.
/// </summary>
public static class OpenGround
{
    const double MaxW = 0.55, MaxH = 0.40;   // degrees: about 40 km x 44 km at 48° N, a few thousand cells at most
    static readonly ConcurrentDictionary<string, (DateTime At, string Json)> Cache = new();
    static readonly GeometryFactory Gf = NtsGeometryServices.Instance.CreateGeometryFactory(srid: 4326);

    public static void Map(WebApplication app)
    {
        app.MapGet("/api/claims/open", async (string? bbox, HttpContext h, CancellationToken ct) =>
        {
            var b = (bbox ?? "").Split(',').Select(v => double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ? x : double.NaN).ToArray();
            if (b.Length != 4 || b.Any(double.IsNaN) || b[2] <= b[0] || b[3] <= b[1]) return Results.BadRequest("bbox=w,s,e,n");
            if (b[2] - b[0] > MaxW || b[3] - b[1] > MaxH) return Results.Json(new { tooBig = true });
            // round outward to 0.02° so small pans reuse the same answer
            double R(double v, bool up) => (up ? Math.Ceiling(v * 50) : Math.Floor(v * 50)) / 50;
            var box = new Envelope(R(b[0], false), R(b[2], true), R(b[1], false), R(b[3], true));
            var key = string.Join(",", new[] { box.MinX, box.MinY, box.MaxX, box.MaxY }.Select(v => v.ToString("0.00", CultureInfo.InvariantCulture)));
            h.Response.Headers.CacheControl = "private, max-age=600";
            if (Cache.TryGetValue(key, out var c) && c.At > DateTime.UtcNow.AddMinutes(-30)) return Results.Text(c.Json, "application/json");
            try
            {
                var cellsTask = Mlas.QueryAsync(0, "CELL_KEY_ID,CELL_LABEL,AREA_HA", "CELL_STATUS_CODE='A'", box, true, ct);
                var twpTask = Mlas.QueryAsync(14, "MNDM_NAME", "1=1", box, true, ct);
                await Task.WhenAll(cellsTask, twpTask);
                var twps = twpTask.Result.Select(t => (Name: Mlas.Title(Mlas.Str(t.Attr, "MNDM_NAME")), G: Mlas.PolygonFromRings(t.Rings))).Where(t => t.G is not null).ToList();
                var sb = new StringBuilder("{\"read\":\"").Append(DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)).Append("\",\"cells\":[");
                var n = 0;
                foreach (var (a, rings) in cellsTask.Result)
                {
                    if (rings.Count == 0) continue;
                    var g = Mlas.PolygonFromRings(rings);
                    if (g is null) continue;
                    var at = g.InteriorPoint;
                    var tw = twps.FirstOrDefault(t => t.G!.EnvelopeInternal.Contains(at.Coordinate) && t.G.Contains(at)).Name ?? "";
                    var ha = a.TryGetPropertyValue("AREA_HA", out var v) && v is not null && double.TryParse(v.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 0;
                    if (n++ > 0) sb.Append(',');
                    sb.Append("{\"l\":").Append(System.Text.Json.JsonSerializer.Serialize(Mlas.Str(a, "CELL_KEY_ID") is { Length: > 0 } k ? k : Mlas.Str(a, "CELL_LABEL")))
                      .Append(",\"tw\":").Append(System.Text.Json.JsonSerializer.Serialize(tw))
                      .Append(",\"ha\":").Append(Math.Round(ha, 1).ToString(CultureInfo.InvariantCulture))
                      .Append(",\"r\":[").Append(string.Join(",", rings.Select(r => "[" + string.Join(",", r.Select(p => $"[{F(p[0])},{F(p[1])}]")) + "]"))).Append("]}");
                }
                sb.Append("]}");
                var json = sb.ToString();
                if (Cache.Count > 400) Cache.Clear();
                Cache[key] = (DateTime.UtcNow, json);
                return Results.Text(json, "application/json");
            }
            catch (Exception) when (!ct.IsCancellationRequested) { return Results.StatusCode(StatusCodes.Status502BadGateway); }
        }).RequireAuthorization("DataRoom");
    }

    static string F(double v) => Math.Round(v, 5).ToString(CultureInfo.InvariantCulture);
}
