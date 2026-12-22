using Microsoft.EntityFrameworkCore;
using OreBrain.Data;

namespace OreBrain.Services;

/// <summary>The /map search box (2026-12-22): type part of a township or a mine / showing name and go there. Public names only (MDI and the
/// townships named in MDI and the drill-hole records); the set's own properties are matched in the page. Lists kept in memory 6 h.</summary>
public static class FindPlace
{
    sealed record Hit(string Kind, string Name, string? Note, double Lat, double Lon, double? W, double? S, double? E, double? N, string? Id, int Rank);
    static (List<Hit> All, DateTime At)? _list;
    static readonly SemaphoreSlim _gate = new(1, 1);

    static async Task<List<Hit>> ListAsync(AppDbContext db, CancellationToken ct)
    {
        if (_list is { } l && DateTime.UtcNow - l.At < TimeSpan.FromHours(6)) return l.All;
        await _gate.WaitAsync(ct);
        try
        {
            if (_list is { } l2 && DateTime.UtcNow - l2.At < TimeSpan.FromHours(6)) return l2.All;
            var all = new List<Hit>();
            var mdi = await db.MdiOccurrences.AsNoTracking().Where(m => m.Name != null)
                .Select(m => new { m.MdiId, m.Name, m.Status, m.Primary, m.Township, m.Lat, m.Lon }).ToListAsync(ct);
            foreach (var m in mdi)
                all.Add(new("Mine or showing", m.Name!, string.Join(" · ", new[] { m.Status, Short(m.Primary), m.Township is null ? null : Title(m.Township) + " twp" }.Where(x => !string.IsNullOrEmpty(x))),
                    m.Lat, m.Lon, null, null, null, null, m.MdiId, Rank(m.Status)));
            // a township's box = the spread of the records filed in it (MDI and drill holes), trimmed of far-off strays by using the middle 96%
            var pts = mdi.Where(m => m.Township != null).Select(m => (T: m.Township!, m.Lat, m.Lon)).ToList();
            pts.AddRange((await db.DrillHoles.AsNoTracking().Where(d => d.Township != null).Select(d => new { d.Township, d.Lat, d.Lon }).ToListAsync(ct))
                .Select(d => (T: d.Township!, d.Lat, d.Lon)));
            foreach (var g in pts.GroupBy(p => p.T.Trim().ToUpperInvariant()))
            {
                var la = g.Select(p => p.Lat).OrderBy(x => x).ToList(); var lo = g.Select(p => p.Lon).OrderBy(x => x).ToList();
                int a = (int)(la.Count * .02), b = Math.Max(a, la.Count - 1 - a);
                all.Add(new("Township", Title(g.First().T) + " township", g.Count() + " public records", la[la.Count / 2], lo[lo.Count / 2], lo[a], la[a], lo[b], la[b], null, 0));
            }
            _list = (all, DateTime.UtcNow);
            return all;
        }
        finally { _gate.Release(); }
    }

    static int Rank(string? s) => s switch { "Producing Mine" => 0, "Past Producing Mine" => 1, "Deposit" => 2, "Past Producing Mine (Low Tonnage)" => 3, "Prospect" => 4, _ => 5 };
    static string? Short(string? metals) => metals is null ? null : string.Join(", ", metals.Split(',').Take(2).Select(x => x.Trim()));
    static string Title(string s) => System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(s.Trim().ToLowerInvariant());

    public static void Map(WebApplication app)
    {
        app.MapGet("/api/find", async (string? q, AppDbContext db, HttpContext h) =>
        {
            h.Response.Headers.CacheControl = "private, no-store";
            q = q?.Trim();
            if (string.IsNullOrEmpty(q) || q.Length < 2 || q.Length > 80) return Results.Json(Array.Empty<object>());
            var list = await ListAsync(db, h.RequestAborted);
            var words = q.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            // every typed word must start a word of the name; whole-name starts first, then townships, then by mine status
            var hits = list.Select(x => (x, n: x.Name.ToLowerInvariant()))
                .Where(t => words.All(w => t.n.StartsWith(w) || t.n.Contains(" " + w) || t.n.Contains("-" + w) || t.n.Contains("(" + w)))
                .OrderBy(t => t.n.StartsWith(words[0]) ? 0 : 1).ThenBy(t => t.x.Kind == "Township" ? 0 : 1).ThenBy(t => t.x.Rank).ThenBy(t => t.x.Name.Length)
                .Take(12).Select(t => t.x).ToList();
            return Results.Json(hits.Select(x => new { kind = x.Kind, name = x.Name, note = x.Note, lat = x.Lat, lon = x.Lon, box = x.W is null ? null : new[] { x.W, x.S, x.E, x.N }, id = x.Id }));
        }).RequireAuthorization("DataRoom");
    }
}
