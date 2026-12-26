using Microsoft.EntityFrameworkCore;
using OreBrain.Data;

namespace OreBrain.Services;

/// <summary>"Why this score" + how well each score is backed by data (2026-12-25, Graham: "Start step 1" of Knowledge Base\2026-12-25-best-of-each-plan.md).
/// GET /api/rank/why?id=&lt;MDI id&gt; (or ?lat=&amp;lon=[&amp;family=], the best graded record within 1 km) = one graded record, every line of the grading table:
/// its points, the reason recorded for this record, the level rules, the source, and the report + page where that applies.
/// GET /api/rank/coverage[?family=] = for every graded record, how many of five kinds of direct evidence are on record there (for faded "thin data" shading).
/// Why evidence, not the share of weight measured: rock, fault, contact, camp etc. are worked out everywhere, so by weight every record was 73-100% measured
/// (grading file 2026-12-25) and nothing would ever look thin. The five: a drill hole within 500 m, drill results read, alteration words in reports within 1 km,
/// a lake-sediment/till sample within 3 km, any ground survey filed over the spot. 0-1 = Thin data (2,435 of 9,921), 2-3 = Partly covered (6,528), 4-5 = Well covered (958).
/// Read-only over the stored grading file (Grading.LoadAsync); weights from Grading.Current. Kept apart from Grading.cs (owned by another session):
/// the score follows Grading.Places - keep them alike. Names come from MdiOccurrences (scrubbed of people), never from the grading file.
/// Same gate as Rank my property (RankProperty.Allowed).</summary>
public static class ScoreWhy
{
    /// <summary>Evidence count at or below Thin = "Thin data"; at or above Well = "Well covered"; between = "Partly covered".</summary>
    public const int Thin = 1, Well = 4;

    public static string Cover(int n) => n >= Well ? "Well covered" : n > Thin ? "Partly covered" : "Thin data";

    /// <summary>The five kinds of direct evidence and whether each is on record at this record. Reads the stored lines only (Grading.cs owns how they are made):
    /// "room"'s reason starts "No drill hole on record" when there is none (Grading.Build) - if that wording changes there, change it here.</summary>
    public static (string Label, bool Has)[] Evidence(Grading.Book b, Grading.Spot s)
    {
        double V(string k) { int i = Array.IndexOf(b.Keys, k); return i >= 0 && i < s.V.Length ? s.V[i] : -1; }
        string W(string k) { int i = Array.IndexOf(b.Keys, k); return i >= 0 && i < s.Why.Length ? s.Why[i] ?? "" : ""; }
        return
        [
            ("A drill hole within 500 m", Array.IndexOf(b.Keys, "room") >= 0 && !W("room").StartsWith("No drill hole", StringComparison.OrdinalIgnoreCase)),
            ("Drill results read from the reports (AI-read, not all checked yet)", V("grade") >= 0),
            ("Reports within 1 km that describe the rock's alteration", V("alteration") >= 0),
            ("A lake-sediment or till sample within 3 km", V("lakegold") >= 0),
            ("A ground survey filed over the spot", V("surveys") > 0),
        ];
    }

    public static void Map(WebApplication app)
    {
        app.MapGet("/api/rank/why", async (string? id, double? lat, double? lon, string? family, AppDbContext db, IWebHostEnvironment env, HttpContext h, CancellationToken ct) =>
        {
            h.Response.Headers.CacheControl = "private, no-store";
            if (!RankProperty.Allowed(h.User, env)) return Results.StatusCode(403);
            if (await Grading.LoadAsync(env) is not { } book) return Results.Json(new { error = "The grading table has not been built yet." }, statusCode: 503);
            var t = Grading.Current(env).Table;

            Grading.Spot? s = null;
            if (!string.IsNullOrWhiteSpace(id)) s = book.Spots.FirstOrDefault(x => x.Id.Equals(id.Trim(), StringComparison.OrdinalIgnoreCase));
            else if (lat is double la && lon is double lo)
            {
                var places = Grading.Places(book, t);
                s = book.Spots.Where(x => (string.IsNullOrEmpty(family) || x.Family == family) && Km(la, lo, x.Lat, x.Lon) <= 1)
                    .OrderBy(x => places.TryGetValue(x.Id, out var p) ? p.Rank : int.MaxValue).ThenBy(x => Km(la, lo, x.Lat, x.Lon)).FirstOrDefault();
            }
            if (s is null) return Results.Json(new { error = "No graded record here." }, statusCode: 404);

            var place = Grading.Places(book, t).GetValueOrDefault(s.Id);
            var mdi = await db.MdiOccurrences.AsNoTracking().Where(m => m.MdiId == s.Id).Select(m => new { m.Name, m.InfoLink }).FirstOrDefaultAsync(ct);
            var crit = book.Keys.Select(k => t.Criteria.FirstOrDefault(c => c.Key == k)).ToArray();
            double W(int i) => crit[i]?.Weight ?? 0;
            double all = Enumerable.Range(0, book.Keys.Length).Sum(W);
            double got = Enumerable.Range(0, Math.Min(s.V.Length, book.Keys.Length)).Where(i => s.V[i] >= 0).Sum(W);
            var ev = Evidence(book, s); int nEv = ev.Count(e => e.Has);

            return Results.Json(new
            {
                id = s.Id, name = mdi?.Name, link = mdi?.InfoLink ?? s.Link, status = s.Status, metals = s.Metals, family = s.Family,
                township = s.Township, district = s.District, lat = Math.Round(s.Lat, 5), lon = Math.Round(s.Lon, 5), land = s.Land, stop = s.Stop,
                built = book.BuiltUtc,
                rank = place?.Rank, of = place?.Of, score = place?.Score, grade = place?.Grade, potential = place?.Potential, practical = place?.Practical, under = place?.Under,
                evidence = ev.Select(e => new { label = e.Label, has = e.Has }), evidenceOn = nEv, evidenceOf = ev.Length, coverLabel = Cover(nEv),
                measuredWeight = all == 0 ? 0 : Math.Round(got / all * 100),
                lines = book.Keys.Select((k, i) =>
                {
                    var c = crit[i]; var v = i < s.V.Length ? s.V[i] : -1; bool measured = v >= 0;
                    return new
                    {
                        key = k, group = c?.Group, label = c?.Label ?? k, weight = W(i), kind = c?.Score ?? "potential", measured,
                        value = measured ? Math.Round(v * 100) : (double?)null,
                        points = measured && got > 0 ? Math.Round(v * W(i) / got * 100, 1) : (double?)null,   // its share of this record's score, out of 100
                        of = got > 0 && measured ? Math.Round(W(i) / got * 100, 1) : (double?)null,
                        why = i < s.Why.Length ? s.Why[i] : null, levels = c?.Levels, source = c?.Source,
                        report = k == "grade" && s.Report is not null ? s.Report : null, page = k == "grade" && s.Report is not null ? s.Page : (int?)null,
                    };
                }),
            });
        }).RequireAuthorization("DataRoom");

        app.MapGet("/api/rank/coverage", async (string? family, IWebHostEnvironment env, HttpContext h) =>
        {
            h.Response.Headers.CacheControl = "private, no-store";
            if (!RankProperty.Allowed(h.User, env)) return Results.StatusCode(403);
            if (await Grading.LoadAsync(env) is not { } book) return Results.Json(new { error = "The grading table has not been built yet." }, statusCode: 503);
            var rows = book.Spots.Where(s => s.Stop is null && (string.IsNullOrEmpty(family) || s.Family == family))
                .Select(s => new { s.Id, N = Evidence(book, s).Count(e => e.Has) }).ToList();
            return Results.Json(new
            {
                thin = Thin, well = Well, of = 5, n = rows.Count,
                counts = new { well = rows.Count(r => r.N >= Well), partly = rows.Count(r => r.N > Thin && r.N < Well), thin = rows.Count(r => r.N <= Thin) },
                ids = rows.Select(r => r.Id), e = rows.Select(r => r.N),
            });
        }).RequireAuthorization("DataRoom");
    }

    static double Km(double a1, double o1, double a2, double o2)
    {
        double R = 6371, dA = (a2 - a1) * Math.PI / 180, dO = (o2 - o1) * Math.PI / 180;
        double x = Math.Sin(dA / 2) * Math.Sin(dA / 2) + Math.Cos(a1 * Math.PI / 180) * Math.Cos(a2 * Math.PI / 180) * Math.Sin(dO / 2) * Math.Sin(dO / 2);
        return 2 * R * Math.Asin(Math.Sqrt(x));
    }
}
