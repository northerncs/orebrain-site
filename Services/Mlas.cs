using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite;
using NetTopologySuite.Algorithm;
using NetTopologySuite.Geometries;
using NetTopologySuite.Operation.Union;
using OreBrain.Data;

namespace OreBrain.Services;

/// <summary>
/// Pulls Ontario mining land tenure from MLAS (the province's public Mining Lands Administration System) for the highlight sets, and
/// builds each property's outline from it. The query code is copied from kirklandgold.com's Services/CampClaims.cs (2026-12-18) and
/// widened from one camp to any part of Ontario. Only what a set's rules ask for is pulled and kept (table MlasTenures):
///  * a property with an MLAS client number + townships gets that client's tenure in those townships;
///  * a neighbour with a client number + "near km" gets that client's tenure within that distance of the set's own ground;
///  * numbers typed in by hand are always fetched (no holder kept for them).
/// Tenure the client holds that no property took is listed in the set's pull note, so Graham can say where it belongs.
/// </summary>
public static class Mlas
{
    const string Url = "https://ws.lioservices.lrc.gov.on.ca/arcgis2/rest/services/MLAS/mlas_op/MapServer";
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(3) };
    static readonly SemaphoreSlim Gate = new(1, 1);
    static readonly GeometryFactory Gf = NtsGeometryServices.Instance.CreateGeometryFactory(srid: 4326);

    /// <summary>MLAS id for a kind + number ("lease", "108929" → "LEA-108929"); a number that already has a prefix stays.</summary>
    public static string IdOf(string kind, string number) =>
        number.Contains('-') ? number.ToUpperInvariant() : kind switch { "lease" => "LEA-" + number, "patent" => "PAT-" + number, "licence" => "MLO-" + number, _ => number };
    static (string Kind, string Number) Split(string id) => id.Split('-') is [var p, var n] ? (p.ToUpperInvariant() switch
        { "LEA" => "lease", "PAT" => "patent", "MLO" => "licence", _ => "other" }, n) : ("claim", id);
    static int? LayerOf(string id) => id.Split('-')[0].ToUpperInvariant() switch { "LEA" => 3, "PAT" => 5, "MLO" => 4, var x when x.All(char.IsDigit) => 1, _ => null };

    public record Result(int Properties, int Matched, int Tenures, string Report);

    /// <summary>Pull and match one set (every set when setId is null). Writes MlasTenures, the properties' "mlas" numbers, outlines,
    /// centres and match notes, and the set's pull note. Takes a minute or two (MLAS is slow).</summary>
    public static async Task<List<Result>> PullAsync(AppDbContext db, int? setId, CancellationToken ct = default)
    {
        await Gate.WaitAsync(ct);
        try
        {
            var results = new List<Result>();
            var sets = await db.HighlightSets.Include(s => s.Properties).ThenInclude(p => p.Claims)
                .Where(s => setId == null || s.Id == setId).OrderBy(s => s.SortOrder).ToListAsync(ct);
            var clientIds = new Dictionary<string, HashSet<string>>();     // client → every tenure id MLAS lists for it (layer 25)
            var townships = new List<(string Name, Geometry G)>();          // grows as areas are visited
            foreach (var set in sets) results.Add(await PullSetAsync(db, set, clientIds, townships, ct));
            return results;
        }
        finally { Gate.Release(); }
    }

    static async Task<Result> PullSetAsync(AppDbContext db, HighlightSet set, Dictionary<string, HashSet<string>> clientIds,
        List<(string Name, Geometry G)> townships, CancellationToken ct)
    {
        var today = DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var leftOver = new Dictionary<string, List<MlasTenure>>();          // client → its tenure that no own-ground rule took
        int matched = 0, tenures = 0;
        Geometry? own = null;

        foreach (var p in set.Properties.OrderBy(p => p.IsNeighbour).ThenBy(p => p.SortOrder))   // own ground first: neighbours measure from it
        {
            var found = new List<MlasTenure>();
            string? why = null;
            var client = string.IsNullOrWhiteSpace(p.MlasClient) ? null : new string(p.MlasClient.Where(char.IsDigit).ToArray());
            if (client is { Length: > 0 })
            {
                var ids = await ClientIdsAsync(client, clientIds, ct);
                if (p.MlasNearKm is > 0 && p.IsNeighbour)
                {
                    if (own is null) why = "no outline for the set's own ground yet, so \"near\" can't be measured";
                    else
                    {
                        // one small search box per block of the set's own ground (its parts can be hundreds of km apart)
                        var km = p.MlasNearKm.Value;
                        var near = new List<MlasTenure>();
                        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        foreach (var env in Blocks(own))
                        {
                            env.ExpandBy(km / (111.32 * Math.Cos(env.Centre.Y * Math.PI / 180)), km / 110.57);
                            foreach (var layer in new[] { 1, 3, 4, 5 })
                                foreach (var t in await FetchAsync(layer, null, env, ct))
                                    if (ids.Contains(t.TenureId) && seen.Add(t.TenureId) && t.Outline is not null && Km(t.Outline, own) <= km) { t.Client = client; near.Add(t); }
                        }
                        found.AddRange(near);
                        if (near.Count == 0) why = $"MLAS client {client} holds nothing within {km:0.#} km of the set's own ground";
                    }
                }
                else
                {
                    var all = await FetchByIdsAsync(ids, ct);
                    foreach (var t in all) t.Client = client;
                    await TownshipsAsync(all, townships, ct);
                    var want = (p.MlasTownships ?? "").Split([',', ';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .Select(x => x.ToUpperInvariant()).ToHashSet();
                    var mine = want.Count == 0 ? all : all.Where(t => t.Township is not null && want.Contains(t.Township.ToUpperInvariant())).ToList();
                    found.AddRange(mine);
                    if (!p.IsNeighbour)
                    {
                        if (!leftOver.ContainsKey(client)) leftOver[client] = all;
                        foreach (var t in mine) taken.Add(t.TenureId);
                    }
                    if (mine.Count == 0) why = want.Count == 0 ? $"MLAS client {client} holds nothing" : $"MLAS client {client} holds nothing in {p.MlasTownships}";
                }
            }

            // numbers typed in by hand: fetched by number; no holder is kept for them
            var manual = p.Claims.Where(c => c.Source != "mlas").Select(c => IdOf(c.Kind, c.Number)).Where(id => !found.Any(f => f.TenureId == id)).ToList();
            if (manual.Count > 0)
            {
                var got = await FetchByIdsAsync(manual.ToHashSet(), ct);
                foreach (var t in got) t.Holder = null;
                await TownshipsAsync(got, townships, ct);
                found.AddRange(got);
                var missing = manual.Except(got.Select(g => g.TenureId), StringComparer.OrdinalIgnoreCase).ToList();
                if (missing.Count > 0) why = $"{missing.Count} typed-in number(s) not found in MLAS: {string.Join(", ", missing.Take(8))}";
            }

            // save: tenure rows, the property's "mlas" numbers, outline and centre, and what was found
            await UpsertAsync(db, found, ct);
            tenures += found.Count;
            db.HighlightClaims.RemoveRange(p.Claims.Where(c => c.Source == "mlas" && !found.Any(f => f.TenureId == IdOf(c.Kind, c.Number))));
            foreach (var t in found)
            {
                var (kind, num) = Split(t.TenureId);
                if (!p.Claims.Any(c => IdOf(c.Kind, c.Number) == t.TenureId)) p.Claims.Add(new HighlightClaim { Number = num, Kind = kind, Source = "mlas" });
            }
            // own ground: cell claims less the leases and patents in their cells (2026-12-23: Eby-Otto drew 316 ha, holds ~285); neighbours as MLAS draws them
            var shape = Union(p.IsNeighbour ? found.Select(f => f.Outline).OfType<Geometry>() : await HeldAsync(found, ct));
            if (shape is not null && shape is not (NetTopologySuite.Geometries.Polygon or MultiPolygon)) shape = Geographic(shape.Buffer(0));
            p.Outline = shape;
            if (shape is not null) { var c = shape.InteriorPoint; p.Lat = Math.Round(c.Y, 5); p.Lon = Math.Round(c.X, 5); }
            if (found.Count > 0)
            {
                matched++;
                var kinds = found.GroupBy(f => f.Kind).Select(g => $"{g.Count()} {g.Key}{(g.Count() == 1 ? "" : "s")}");
                var tw = found.Select(f => f.Township).OfType<string>().Distinct().OrderBy(x => x);
                p.MatchNote = $"MLAS {today}: {string.Join(", ", kinds)}" + (tw.Any() ? $" in {string.Join(", ", tw)}" : "") +
                              (client is not null ? $" (client {client})" : "") + (why is not null ? $". Note: {why}" : "");
                if (!p.IsNeighbour && shape is not null) own = own is null ? shape : Union([own, shape]);
            }
            else p.MatchNote = $"Not matched ({today}): " + (why ?? "no MLAS rule and no numbers - needs Graham (who holds it, or its claim numbers)");
            p.MatchedUtc = DateTime.UtcNow;
        }

        // the clients' tenure no property took, by township, for Graham to place
        var notes = new List<string>();
        foreach (var (client, all) in leftOver)
        {
            var rest = all.Where(t => !taken.Contains(t.TenureId)).ToList();
            if (rest.Count == 0) continue;
            notes.Add($"Client {client}: {rest.Count} more not in any property - " + string.Join(", ",
                rest.GroupBy(t => t.Township ?? "township unknown").OrderByDescending(g => g.Count()).Select(g => $"{g.Key} {g.Count()}")));
        }
        set.PulledUtc = DateTime.UtcNow;
        set.PullNote = notes.Count == 0 ? null : string.Join("\n", notes);
        await db.SaveChangesAsync(ct);
        return new Result(set.Properties.Count, matched, tenures, $"{set.Name}: {matched} of {set.Properties.Count} matched, {tenures} tenure pieces" + (notes.Count > 0 ? "; " + string.Join("; ", notes) : ""));
    }

    // ---------- tenure fetches ----------
    static async Task<HashSet<string>> ClientIdsAsync(string client, Dictionary<string, HashSet<string>> cache, CancellationToken ct)
    {
        if (cache.TryGetValue(client, out var have)) return have;
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (a, _) in await QueryAsync(25, "TENURE_NUMBER_ID", $"HOLDER LIKE '%({client})%'", null, false, ct)) ids.Add(Str(a, "TENURE_NUMBER_ID"));
        return cache[client] = ids;
    }

    /// <summary>Pieces by number, asked live of MLAS and kept in MlasTenures (the property override, Admin › Properties › Edit). Missing = numbers MLAS doesn't list.</summary>
    internal static async Task<(List<MlasTenure> Found, List<string> Missing)> ByNumbersAsync(AppDbContext db, IReadOnlyCollection<string> ids, CancellationToken ct)
    {
        await Gate.WaitAsync(ct);
        try
        {
            var got = await FetchByIdsAsync(ids.ToHashSet(StringComparer.OrdinalIgnoreCase), ct);
            await TownshipsAsync(got, [], ct);
            await UpsertAsync(db, got, ct);
            await db.SaveChangesAsync(ct);
            return (got, ids.Except(got.Select(g => g.TenureId), StringComparer.OrdinalIgnoreCase).ToList());
        }
        finally { Gate.Release(); }
    }
    internal static Geometry? UnionOf(IEnumerable<Geometry> parts) => Union(parts);

    /// <summary>Every lease and patent (anyone's) MLAS lists in a box, as one shape. A cell claim never takes in land already under a lease or patent:
    /// MLAS draws a boundary-cell claim as the whole grid cell, so its real ground is the cell less this (Eby-Otto: 316 ha drawn, ~285 ha held).</summary>
    internal static async Task<Geometry?> LeasesAndPatentsAsync(Envelope env, CancellationToken ct)
    {
        await Gate.WaitAsync(ct);
        try { return await PriorAsync(env, ct); }
        finally { Gate.Release(); }
    }
    static async Task<Geometry?> PriorAsync(Envelope env, CancellationToken ct)
    {
        var all = new List<Geometry>();
        foreach (var layer in new[] { 3, 5 }) all.AddRange((await FetchAsync(layer, null, env, ct)).Select(t => t.Outline).OfType<Geometry>());
        return Union(all);
    }

    /// <summary>The pieces' outlines with every cell claim cut back by leases and patents in its cell (see LeasesAndPatentsAsync).</summary>
    static async Task<List<Geometry>> HeldAsync(List<MlasTenure> found, CancellationToken ct)
    {
        var shapes = found.Where(f => f.Outline is not null).ToList();
        if (!shapes.Any(f => f.Kind == "claim")) return shapes.Select(f => f.Outline!).ToList();
        var box = new Envelope(); foreach (var f in shapes) box.ExpandToInclude(f.Outline!.EnvelopeInternal);
        var prior = await PriorAsync(box, ct);
        return shapes.Select(f => f.Kind == "claim" && prior is not null && prior.Intersects(f.Outline!) ? Slivers(f.Outline!.Difference(prior)) : f.Outline!).Where(g => !g.IsEmpty).ToList();
    }
    /// <summary>A cut cell less the hair-thin strips a cut leaves where two surveys don't quite meet (under ~0.2 ha, or under ~10 m wide).</summary>
    internal static Geometry Slivers(Geometry g)
    {
        var keep = Enumerable.Range(0, g.NumGeometries).Select(g.GetGeometryN).OfType<Polygon>()
            .Where(x => x.Area > 2.5e-7 && x.Buffer(-0.00007).Area > 0).Cast<Geometry>().ToList();
        return keep.Count == 0 ? Gf.CreatePolygon() : keep.Count == 1 ? keep[0] : Gf.CreateMultiPolygon(keep.Cast<Polygon>().ToArray());
    }

    static async Task<List<MlasTenure>> FetchByIdsAsync(IEnumerable<string> ids, CancellationToken ct)
    {
        var list = new List<MlasTenure>();
        foreach (var g in ids.Where(i => LayerOf(i) is not null).GroupBy(i => LayerOf(i)!.Value))
            foreach (var chunk in g.Chunk(150))
                list.AddRange(await FetchAsync(g.Key, "TENURE_NUMBER_ID IN (" + string.Join(",", chunk.Select(i => "'" + i.Replace("'", "") + "'")) + ")", null, ct));
        return list;
    }

    static async Task<List<MlasTenure>> FetchAsync(int layer, string? where, Envelope? env, CancellationToken ct)
    {
        var fields = layer == 1 ? "TENURE_NUMBER_ID,TENURE_STATUS_DESC,ISSUE_DATE,CLAIM_DUE_DATE,HOLDER" : "TENURE_NUMBER_ID,AREA_IN_HECTARES";
        var kind = layer switch { 1 => "claim", 3 => "lease", 5 => "patent", 4 => "licence", _ => "other" };
        var list = new List<MlasTenure>();
        foreach (var (a, rings) in await QueryAsync(layer, fields, where ?? "1=1", env, true, ct))
        {
            var g = Polygon(rings);
            list.Add(new MlasTenure
            {
                TenureId = Str(a, "TENURE_NUMBER_ID"), Kind = kind, Outline = g,
                Holder = layer == 1 ? Cut(System.Text.RegularExpressions.Regex.Replace(Str(a, "HOLDER"), @"\s+", " "), 400) : null,
                Status = layer == 1 ? Cut(Str(a, "TENURE_STATUS_DESC"), 60) : null,
                IssueDate = layer == 1 ? Date(a, "ISSUE_DATE") : null, DueDate = layer == 1 ? Date(a, "CLAIM_DUE_DATE") : null,
                AreaHa = a.TryGetPropertyValue("AREA_IN_HECTARES", out var v) && v is not null ? Math.Round((double)v, 2) : g is null ? null : Math.Round(Ha(g), 2),
            });
        }
        return list;
    }

    /// <summary>Puts each tenure's township (MLAS layer 14, by its inside point); fetches the townships of any new area once.</summary>
    static async Task TownshipsAsync(List<MlasTenure> list, List<(string Name, Geometry G)> towns, CancellationToken ct)
    {
        var todo = list.Where(t => t.Outline is not null).ToList();
        var missing = todo.Where(t => !towns.Any(w => w.G.EnvelopeInternal.Contains(t.Outline!.InteriorPoint.Coordinate) && w.G.Contains(t.Outline.InteriorPoint))).ToList();
        if (missing.Count > 0)
        {
            // one query per ~0.5° area the missing pieces fall in (pieces can be far apart, e.g. Kirkland Lake and Shebandowan)
            foreach (var area in missing.GroupBy(t => (Math.Floor(t.Outline!.InteriorPoint.X * 2), Math.Floor(t.Outline.InteriorPoint.Y * 2))))
            {
                var env = new Envelope();
                foreach (var t in area) env.ExpandToInclude(t.Outline!.EnvelopeInternal);
                foreach (var (a, rings) in await QueryAsync(14, "MNDM_NAME", "1=1", env, true, ct))
                    if (Polygon(rings) is { } g && !towns.Any(w => w.Name == Str(a, "MNDM_NAME") && w.G.EqualsExact(g)))
                        towns.Add((Title(Str(a, "MNDM_NAME")), g));
            }
        }
        foreach (var t in todo)
        {
            var pt = t.Outline!.InteriorPoint;
            t.Township = towns.FirstOrDefault(w => w.G.EnvelopeInternal.Contains(pt.Coordinate) && w.G.Contains(pt)).Name;
        }
    }

    static async Task UpsertAsync(AppDbContext db, List<MlasTenure> found, CancellationToken ct)
    {
        var ids = found.Select(f => f.TenureId).ToList();
        var have = new Dictionary<string, MlasTenure>(StringComparer.OrdinalIgnoreCase);
        foreach (var chunk in ids.Chunk(500))
            foreach (var t in await db.MlasTenures.Where(t => chunk.Contains(t.TenureId)).ToListAsync(ct)) have[t.TenureId] = t;
        foreach (var f in found.GroupBy(f => f.TenureId, StringComparer.OrdinalIgnoreCase).Select(g => g.First()))
        {
            if (have.TryGetValue(f.TenureId, out var t))
            {
                t.Kind = f.Kind; t.Client = f.Client ?? t.Client; t.Holder = f.Client is null ? null : f.Holder; t.Status = f.Status; t.Township = f.Township;
                t.IssueDate = f.IssueDate; t.DueDate = f.DueDate; t.AreaHa = f.AreaHa; t.Outline = f.Outline; t.PulledUtc = DateTime.UtcNow;
            }
            else db.MlasTenures.Add(f);
        }
    }

    // ---------- MLAS query (paged, WGS84 out) – copied from kirklandgold.com CampClaims.QueryAsync, envelope in WGS84 ----------
    internal static async Task<List<(JsonObject Attr, List<List<double[]>> Rings)>> QueryAsync(int layer, string fields, string where, Envelope? env, bool geometry, CancellationToken ct)
    {
        var all = new List<(JsonObject, List<List<double[]>>)>();
        for (int offset = 0; ; )
        {
            var p = new Dictionary<string, string>
            {
                ["where"] = where, ["outFields"] = fields, ["returnGeometry"] = geometry ? "true" : "false", ["outSR"] = "4326",
                ["geometryPrecision"] = "6", ["orderByFields"] = "OBJECTID", ["f"] = "json", ["resultOffset"] = offset.ToString(CultureInfo.InvariantCulture),
                ["resultRecordCount"] = "1000",
            };
            if (env is not null)
            {
                p["geometry"] = string.Join(",", new[] { env.MinX, env.MinY, env.MaxX, env.MaxY }.Select(v => v.ToString("R", CultureInfo.InvariantCulture)));
                p["geometryType"] = "esriGeometryEnvelope"; p["inSR"] = "4326"; p["spatialRel"] = "esriSpatialRelIntersects";
            }
            JsonObject d = null!;
            for (int attempt = 1; ; attempt++)   // MLAS sometimes answers 504 for a moment: up to three tries per page, 5 s apart
            {
                try
                {
                    using var res = await Http.PostAsync($"{Url}/{layer}/query", new FormUrlEncodedContent(p), ct);
                    res.EnsureSuccessStatusCode();
                    d = JsonNode.Parse(await res.Content.ReadAsStringAsync(ct))!.AsObject();
                    // MLAS also answers a passing "Error performing query operation" (code 500) inside a normal reply: try that again too (2026-12-22)
                    if (d["error"] is { } err) throw new InvalidOperationException("MLAS: " + err.ToJsonString());
                    break;
                }
                catch (Exception) when (attempt < 4 && !ct.IsCancellationRequested) { await Task.Delay(5000 * attempt, ct); }
            }
            var feats = d["features"]?.AsArray() ?? [];
            foreach (var f in feats)
            {
                var rings = new List<List<double[]>>();
                foreach (var r in f!["geometry"]?["rings"]?.AsArray() ?? [])
                    rings.Add(r!.AsArray().Select(pt => new[] { (double)pt![0]!, (double)pt[1]! }).ToList());
                all.Add((f["attributes"]!.AsObject(), rings));
            }
            if (feats.Count == 0 || d["exceededTransferLimit"]?.GetValue<bool>() != true) break;
            offset += feats.Count;
        }
        return all;
    }

    /// <summary>How many rows a layer has for a filter (no geometry, no names).</summary>
    internal static async Task<int> CountAsync(int layer, string where, CancellationToken ct)
    {
        for (int attempt = 1; ; attempt++)
            try
            {
                using var res = await Http.PostAsync($"{Url}/{layer}/query", new FormUrlEncodedContent(new Dictionary<string, string> { ["where"] = where, ["returnCountOnly"] = "true", ["f"] = "json" }), ct);
                res.EnsureSuccessStatusCode();
                return (int)JsonNode.Parse(await res.Content.ReadAsStringAsync(ct))!["count"]!;
            }
            catch (Exception) when (attempt < 3 && !ct.IsCancellationRequested) { await Task.Delay(5000, ct); }
    }

    // ---------- geometry ----------
    /// <summary>Esri rings (outer rings clockwise, holes counter-clockwise) → a valid polygon / multipolygon, SRID 4326.</summary>
    public static Geometry? PolygonFromRings(List<List<double[]>> rings) => Polygon(rings);
    static Geometry? Polygon(List<List<double[]>> rings)
    {
        var shells = new List<(LinearRing Ring, List<LinearRing> Holes)>();
        var holes = new List<LinearRing>();
        foreach (var r in rings)
        {
            if (r.Count < 4) continue;
            var cs = r.Select(p => new Coordinate(p[0], p[1])).ToList();
            if (!cs[0].Equals2D(cs[^1])) cs.Add(cs[0].Copy());
            var ring = Gf.CreateLinearRing(cs.ToArray());
            if (Orientation.IsCCW(ring.Coordinates)) holes.Add(ring); else shells.Add((ring, []));
        }
        if (shells.Count == 0) return null;
        foreach (var h in holes)
        {
            var host = shells.FirstOrDefault(s => Gf.CreatePolygon(s.Ring).Contains(Gf.CreatePoint(h.Coordinates[0])));
            host.Holes?.Add(h);
        }
        Geometry g = shells.Count == 1 ? Gf.CreatePolygon(shells[0].Ring, shells[0].Holes.ToArray())
            : Gf.CreateMultiPolygon(shells.Select(s => Gf.CreatePolygon(s.Ring, s.Holes.ToArray())).ToArray());
        if (!g.IsValid) g = g.Buffer(0);
        return Geographic(g);
    }

    /// <summary>The boxes around a shape's parts, merged where they are within ~5 km of each other.</summary>
    static List<Envelope> Blocks(Geometry g)
    {
        var boxes = Enumerable.Range(0, g.NumGeometries).Select(i => g.GetGeometryN(i).EnvelopeInternal.Copy()).ToList();
        for (var merged = true; merged; )
        {
            merged = false;
            for (var i = 0; i < boxes.Count && !merged; i++)
                for (var j = i + 1; j < boxes.Count && !merged; j++)
                {
                    var a = boxes[i].Copy(); a.ExpandBy(0.07, 0.045);
                    if (!a.Intersects(boxes[j])) continue;
                    boxes[i].ExpandToInclude(boxes[j]); boxes.RemoveAt(j); merged = true;
                }
        }
        return boxes;
    }

    static Geometry? Union(IEnumerable<Geometry> parts)
    {
        var list = parts.Where(g => g is not null && !g.IsEmpty).Select(g => g.IsValid ? g : g.Buffer(0)).ToList();
        if (list.Count == 0) return null;
        var u = UnaryUnionOp.Union(list);
        return u is null || u.IsEmpty ? null : Geographic(u);
    }

    /// <summary>SQL Server geography wants each outer ring counter-clockwise and each hole clockwise.</summary>
    internal static Geometry Geographic(Geometry g)
    {
        Polygon Fix(Polygon p)
        {
            LinearRing Ring(LinearRing r, bool ccw) => Orientation.IsCCW(r.Coordinates) == ccw ? r : (LinearRing)r.Reverse();
            return Gf.CreatePolygon(Ring(p.Shell, true), p.Holes.Select(h => Ring(h, false)).ToArray());
        }
        Geometry o = g switch
        {
            Polygon p => Fix(p),
            MultiPolygon m => Gf.CreateMultiPolygon(m.Geometries.OfType<Polygon>().Select(Fix).ToArray()),
            GeometryCollection c => Gf.CreateMultiPolygon(c.Geometries.OfType<Polygon>().Select(Fix)
                .Concat(c.Geometries.OfType<MultiPolygon>().SelectMany(m => m.Geometries.OfType<Polygon>().Select(Fix))).ToArray()),
            _ => g,
        };
        o.SRID = 4326;
        return o;
    }

    /// <summary>Rough distance in km between two WGS84 shapes (scaled to a local flat grid; fine for "within a few km").</summary>
    internal static double Km(Geometry a, Geometry b)
    {
        var lat = (a.EnvelopeInternal.Centre.Y + b.EnvelopeInternal.Centre.Y) / 2;
        var k = Math.Cos(lat * Math.PI / 180);
        Geometry Flat(Geometry g) { var c = g.Copy(); c.Apply(new Scale(k)); c.GeometryChanged(); return c; }
        return Flat(a).Distance(Flat(b)) * 110.9;
    }
    sealed class Scale(double k) : IEntireCoordinateSequenceFilter
    {
        public void Filter(CoordinateSequence seq) { for (var i = 0; i < seq.Count; i++) seq.SetX(i, seq.GetX(i) * k); }
        public bool Done => false;
        public bool GeometryChanged => true;
    }

    static double Ha(Geometry g)
    {
        var lat = g.EnvelopeInternal.Centre.Y;
        return g.Area * 110.57 * 111.32 * Math.Cos(lat * Math.PI / 180) * 100;   // deg² → km² → ha
    }

    internal static string Str(JsonObject a, string k) => a.TryGetPropertyValue(k, out var v) && v is not null ? v.ToString().Trim() : "";
    internal static string? Date(JsonObject a, string k) =>
        a.TryGetPropertyValue(k, out var v) && v is not null && v.GetValueKind() == JsonValueKind.Number
            ? DateTimeOffset.FromUnixTimeMilliseconds((long)(double)v).UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : null;
    static string? Cut(string s, int n) => s.Length == 0 ? null : s.Length <= n ? s : s[..n];
    internal static string Title(string s) => System.Text.RegularExpressions.Regex.Replace(CultureInfo.GetCultureInfo("en-CA").TextInfo.ToTitleCase(s.ToLowerInvariant()),
        @"\bMc([a-z])", m => "Mc" + m.Groups[1].Value.ToUpperInvariant());
}
