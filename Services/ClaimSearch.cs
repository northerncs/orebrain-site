using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;
using NetTopologySuite.Geometries.Prepared;
using NetTopologySuite.Index.Strtree;
using OreBrain.Data;

namespace OreBrain.Services;

/// <summary>
/// Claim search (2026-12-22, Graham: "access to MLAS to search just like their internal", "add district"). MLAS's own search needs a ministry
/// login; its public map layers don't, but they carry no township or district and can't be searched by name across Ontario quickly. So a build
/// reads every claim, lease, patent and licence (layers 1, 3, 5, 4) and the holders' client numbers (layer 25) into MlasClaims, and gives each
/// piece the township (14), resident geologist district (16), mining division (13) and land district (22) its inside point falls in.
/// People are never named (project rule): a client number MLAS spells out as a person is "Private holder". A few minutes; Admin › Public map layers.
/// </summary>
public static class ClaimSearch
{
    public const string SourceKey = "claim-search";
    static readonly SemaphoreSlim Gate = new(1, 1);
    static readonly (int Layer, string Kind)[] Kinds = [(1, "claim"), (3, "lease"), (5, "patent"), (4, "licence")];

    /// <summary>The land-district layer's own spellings, put right for display.</summary>
    static readonly Dictionary<string, string> LandFix = new(StringComparer.OrdinalIgnoreCase)
        { ["NIPPISING"] = "Nipissing", ["PARRY SOUNND"] = "Parry Sound", ["RUSSEL"] = "Russell", ["NIAGARA N"] = "Niagara", ["NIAGARA S"] = "Niagara" };
    public static string Title(string s) => LandFix.TryGetValue(s.Trim(), out var f) ? f
        : CultureInfo.InvariantCulture.TextInfo.ToTitleCase(s.Trim().ToLowerInvariant());

    sealed record Place(IPreparedGeometry G, string Name);

    static async Task<STRtree<Place>> PlacesAsync(int layer, string field, bool title, CancellationToken ct)
    {
        var tree = new STRtree<Place>();
        foreach (var (a, rings) in await Mlas.QueryAsync(layer, field, "1=1", null, true, ct))
            if (Mlas.PolygonFromRings(rings) is { } g && Mlas.Str(a, field) is { Length: > 0 } n)
                tree.Insert(g.EnvelopeInternal, new Place(PreparedGeometryFactory.Prepare(g), title ? Title(n) : n));
        tree.Build();
        return tree;
    }

    static string? At(STRtree<Place> tree, Point p) => tree.Query(p.EnvelopeInternal).FirstOrDefault(x => x.G.Covers(p))?.Name;

    sealed record Raw(string Id, string Kind, string? Type, string? Status, string? Rights, string? Issued, string? Anniv, string? Due, string Holder, Point? At, double? Ha);

    public static async Task<string> BuildAsync(AppDbContext db, CancellationToken ct = default)
    {
        if (!await Gate.WaitAsync(0, ct)) return "Claim search: a build is already running.";
        try
        {
            var t0 = DateTime.UtcNow;
            // holders' client numbers, in MLAS's order (a name printed here = a person)
            var clientsOf = new Dictionary<string, List<(string Id, bool Person)>>(StringComparer.OrdinalIgnoreCase);
            foreach (var (id, holder) in await Holders.ReadAsync(25, "TENURE_NUMBER_ID,HOLDER", false, (a, _) => (Mlas.Str(a, "TENURE_NUMBER_ID"), Mlas.Str(a, "HOLDER")), ct))
                clientsOf[id] = Holders.Clients(holder);
            if (clientsOf.Count < 100_000) throw new InvalidOperationException($"MLAS gave only {clientsOf.Count:N0} holders for all of Ontario; the old list was kept.");

            var raw = new List<Raw>();
            foreach (var (layer, kind) in Kinds)
            {
                var fields = layer == 1 ? "TENURE_NUMBER_ID,TITLE_TYPE_DESC,TENURE_STATUS_DESC,ISSUE_DATE,ANNIVERSARY_DATE,CLAIM_DUE_DATE,HOLDER"
                                        : "TENURE_NUMBER_ID,TITLE_TYPE_DESC,DISPOSITION_LEGAL_RIGHT_DESC,AREA_IN_HECTARES";
                raw.AddRange(await Holders.ReadAsync(layer, fields, true, (a, rings) =>
                {
                    var g = Mlas.PolygonFromRings(rings);
                    var ha = a.TryGetPropertyValue("AREA_IN_HECTARES", out var h) && h is not null && double.TryParse(h.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var hv) ? hv
                        : g is null || g.IsEmpty ? (double?)null : g.Area * 110.57 * 111.32 * Math.Cos(g.EnvelopeInternal.Centre.Y * Math.PI / 180) * 100;
                    return new Raw(Mlas.Str(a, "TENURE_NUMBER_ID"), kind, Cut(Mlas.Str(a, "TITLE_TYPE_DESC"), 60), Cut(Mlas.Str(a, "TENURE_STATUS_DESC"), 40),
                        Cut(Mlas.Str(a, "DISPOSITION_LEGAL_RIGHT_DESC"), 80), Mlas.Date(a, "ISSUE_DATE"), Mlas.Date(a, "ANNIVERSARY_DATE"), Mlas.Date(a, "CLAIM_DUE_DATE"),
                        Mlas.Str(a, "HOLDER"), g is { IsEmpty: false } && g.InteriorPoint is { IsEmpty: false } ip ? ip : null, ha is null ? null : Math.Round(ha.Value, 2));
                }, ct));
            }

            // company names by client number, from the claims layer's names (same order as layer 25); the commonest spelling wins
            var seen = new Dictionary<string, Dictionary<string, int>>();
            foreach (var r in raw.Where(r => r.Holder.Length > 0))
            {
                var cl = clientsOf.GetValueOrDefault(r.Id) ?? []; var sh = Holders.Shares(r.Holder);
                if (sh.Count != cl.Count) continue;
                for (var i = 0; i < cl.Count; i++)
                    if (!cl[i].Person) { var d = seen.TryGetValue(cl[i].Id, out var x) ? x : seen[cl[i].Id] = []; d[sh[i].Name] = d.GetValueOrDefault(sh[i].Name) + 1; }
            }
            var names = seen.ToDictionary(k => k.Key, k => Holders.Tidy(k.Value.MaxBy(v => v.Value).Key));

            var town = await PlacesAsync(14, "MNDM_NAME", true, ct);
            var geo = await PlacesAsync(16, "RES_DIST", false, ct);
            var div = await PlacesAsync(13, "NAME", false, ct);
            var land = await PlacesAsync(22, "NAME", true, ct);

            var rows = new System.Data.DataTable();
            foreach (var (c, t) in new (string, Type)[] { ("TenureId", typeof(string)), ("Kind", typeof(string)), ("Type", typeof(string)), ("Status", typeof(string)), ("Rights", typeof(string)),
                ("Issued", typeof(DateTime)), ("Anniversary", typeof(DateTime)), ("Due", typeof(DateTime)), ("Holders", typeof(string)), ("Clients", typeof(string)), ("Ha", typeof(double)),
                ("Lat", typeof(double)), ("Lon", typeof(double)), ("Township", typeof(string)), ("GeoDistrict", typeof(string)), ("LandDistrict", typeof(string)), ("Division", typeof(string)) })
                rows.Columns.Add(c, t);
            var made = new object?[raw.Count][];
            Parallel.For(0, raw.Count, new ParallelOptions { CancellationToken = ct, MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount / 2) }, i =>
            {
                var r = raw[i];
                var cl = clientsOf.GetValueOrDefault(r.Id) ?? [];
                var sh = Holders.Shares(r.Holder);
                var named = sh.Count == cl.Count;
                var who = cl.Select((c, j) => (c.Person ? "Private holder" : named ? Holders.Tidy(sh[j].Name) : names.GetValueOrDefault(c.Id) ?? $"Company no. {c.Id}")
                    + (named && cl.Count > 1 ? $" ({sh[j].Pct.ToString("0.##", CultureInfo.InvariantCulture)}%)" : "")).Distinct();
                var p = r.At;
                made[i] = [r.Id, r.Kind, r.Type, r.Status, r.Rights, Day(r.Issued), Day(r.Anniv), Day(r.Due), Cut(string.Join("; ", who), 600),
                    cl.Count == 0 ? null : Cut(" " + string.Join(" ", cl.Select(c => c.Id).Distinct()) + " ", 300), r.Ha,
                    p?.Y ?? 0, p?.X ?? 0, p is null ? null : At(town, p), p is null ? null : At(geo, p), p is null ? null : At(land, p), p is null ? null : At(div, p)];
            });
            foreach (var m in made) rows.Rows.Add(m.Select(v => v ?? DBNull.Value).ToArray());

            // swap in one go: the old list stays searchable until the new one is written
            var cs = db.Database.GetConnectionString()!;
            await using (var cn = new SqlConnection(cs))
            {
                await cn.OpenAsync(ct);
                await using var tx = (SqlTransaction)await cn.BeginTransactionAsync(ct);
                await using (var del = new SqlCommand("DELETE FROM MlasClaims", cn, tx) { CommandTimeout = 600 }) await del.ExecuteNonQueryAsync(ct);
                using (var bulk = new SqlBulkCopy(cn, SqlBulkCopyOptions.TableLock, tx) { DestinationTableName = "MlasClaims", BulkCopyTimeout = 1200, BatchSize = 20000 })
                {
                    foreach (System.Data.DataColumn c in rows.Columns) bulk.ColumnMappings.Add(c.ColumnName, c.ColumnName);
                    await bulk.WriteToServerAsync(rows, ct);
                }
                await tx.CommitAsync(ct);
            }

            var src = await db.GeoSources.FirstOrDefaultAsync(s => s.Key == SourceKey, ct) ?? db.GeoSources.Add(new GeoSource { Key = SourceKey }).Entity;
            src.Name = "Claim search list (MLAS claims, leases, patents, licences)";
            src.Url = "https://ws.lioservices.lrc.gov.on.ca/arcgis2/rest/services/MLAS/mlas_op/MapServer";
            src.Publisher = "Ontario Ministry of Mines (MLAS)";
            src.Licence = "© King's Printer for Ontario; ministry terms of use";
            src.RetrievedUtc = DateTime.UtcNow; src.Rows = raw.Count;
            await db.SaveChangesAsync(ct);
            var noTown = made.Count(m => m[13] is null);
            return $"Claim search: {raw.Count:N0} pieces listed ({noTown:N0} outside any township or area) in {(DateTime.UtcNow - t0).TotalMinutes:N1} min.";
        }
        finally
        {
            Gate.Release();
            Lists = null;   // the dropdowns are read again from the new list
            GC.Collect(2, GCCollectionMode.Aggressive, true, true);   // the build holds ~1.5 GB of rows; give it back (SQL Server on the same PC needs it)
        }
    }

    /// <summary>The dropdown values (districts, divisions, statuses), read once per build instead of four DISTINCTs over 434,000 rows per page view.</summary>
    public sealed record Choices(List<string> GeoDistricts, List<string> LandDistricts, List<string> Divisions, List<string> Statuses);
    static volatile Choices? Lists;
    public static async Task<Choices> ChoicesAsync(AppDbContext db, CancellationToken ct)
    {
        if (Lists is { } l) return l;
        var rows = await db.MlasClaims.AsNoTracking().GroupBy(c => new { c.GeoDistrict, c.LandDistrict, c.Division, c.Status })
            .Select(g => g.Key).ToListAsync(ct);
        static List<string> L(IEnumerable<string?> x) => x.Where(v => v != null).Select(v => v!).Distinct().Order().ToList();
        return Lists = new Choices(L(rows.Select(r => r.GeoDistrict)), L(rows.Select(r => r.LandDistrict)), L(rows.Select(r => r.Division)), L(rows.Select(r => r.Status)));
    }

    static DateTime? Day(string? s) => DateTime.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
    static string? Cut(string? s, int n) => string.IsNullOrWhiteSpace(s) ? null : s.Length <= n ? s : s[..n];
}
