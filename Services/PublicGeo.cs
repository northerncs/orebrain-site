using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite;
using NetTopologySuite.Geometries;
using NetTopologySuite.Index.Strtree;
using NetTopologySuite.Simplify;
using OreBrain.Data;

namespace OreBrain.Services;

/// <summary>
/// The public Ontario base layers (ore-brain-plan.md §5): OGS bedrock geology, faults and the Mineral Deposit Inventory, read from the
/// province's GeologyOntario map service (free public data, same LIO server as MLAS) into orebrain_dev, then served to /map fast:
/// kept in memory with a spatial index, cut to the map's box, simplified to the zoom and with pieces smaller than a few pixels left
/// out, so the whole province opens at low detail and gains detail as you zoom in. Every popup names its source (GeoSource).
/// </summary>
public static class PublicGeo
{
    public const string Service = "https://ws.lioservices.lrc.gov.on.ca/arcgis2/rest/services/GeologyOntario/GeologyOntario_Map/MapServer";
    const string Publisher = "Ontario Geological Survey (Ministry of Mines), via the GeologyOntario map service";
    const string Licence = "Open Government Licence – Ontario";
    public static readonly (string Key, int Layer, string Name)[] Layers =
    [
        ("bedrock", 57, "Bedrock geology of Ontario (OGS, about 1:250 000)"),
        ("faults", 54, "Fault lines of Ontario (OGS)"),
        ("mdi", 46, "Ontario Mineral Deposit Inventory (MDI) – mines, deposits, prospects and occurrences"),
    ];
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(3) };
    static readonly GeometryFactory Gf = NtsGeometryServices.Instance.CreateGeometryFactory(srid: 4326);
    static readonly SemaphoreSlim Gate = new(1, 1);

    // ---------- loading ----------
    /// <summary>Replaces one layer's rows with a fresh read of the public service and records its source. Minutes for bedrock.</summary>
    public static async Task<string> LoadAsync(AppDbContext db, string key, CancellationToken ct = default)
    {
        var (_, layer, name) = Layers.First(l => l.Key == key);
        await Gate.WaitAsync(ct);
        try
        {
            db.ChangeTracker.AutoDetectChangesEnabled = false;
            int n = 0;
            var batch = new List<object>();
            async Task Flush() { if (batch.Count == 0) return; db.AddRange(batch); await db.SaveChangesAsync(ct); db.ChangeTracker.Clear(); batch.Clear(); }
            switch (key)
            {
                case "bedrock":
                    await db.OgsBedrocks.ExecuteDeleteAsync(ct);
                    foreach (var (a, g) in await QueryAsync(layer, "OBJECTID,TYPE_ALL,TYPE_P,UNITNAME_P,ROCKTYPE_P,STRAT_P,EON_P,ERA_P,PERIOD_P,PROVINCE_P", 0.0005, ct))
                    {
                        if (g is null) continue;
                        var rock = S(a, "ROCKTYPE_P", 400);
                        batch.Add(new OgsBedrock
                        {
                            Id = (int)(double)a["OBJECTID"]!, TypeAll = S(a, "TYPE_ALL", 40), TypeP = S(a, "TYPE_P", 20), UnitName = S(a, "UNITNAME_P", 200),
                            RockType = rock, Strat = S(a, "STRAT_P", 200), Eon = S(a, "EON_P", 60), Era = S(a, "ERA_P", 80), Period = S(a, "PERIOD_P", 100),
                            Province = S(a, "PROVINCE_P", 60), Group = GroupOf(rock, S(a, "EON_P", 60)), Shape = g,
                        });
                        n++;
                        if (batch.Count >= 500) await Flush();
                    }
                    break;
                case "faults":
                    await db.OgsFaults.ExecuteDeleteAsync(ct);
                    foreach (var (a, g) in await QueryAsync(layer, "OBJECTID,FEATURE,TYPE,LABEL", 0.0005, ct))
                    {
                        if (g is null) continue;
                        batch.Add(new OgsFault { Id = (int)(double)a["OBJECTID"]!, Feature = S(a, "FEATURE", 60), Type = S(a, "TYPE", 20), Label = S(a, "LABEL", 120), Shape = g });
                        n++;
                        if (batch.Count >= 1000) await Flush();
                    }
                    break;
                case "mdi":
                    await db.MdiOccurrences.ExecuteDeleteAsync(ct);
                    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var (a, _) in await QueryAsync(layer, "MDI_IDENT,NAME,ALL_NAMES,STATUS,CLASS,PRIMARY_COMMODITIES,SECONDARY_COMMODITIES,RGP_DISTRICT,TOWNSHIP,LATITUDE_DD,LONGITUDE_DD,INFO_LINK", null, ct, geometry: false))
                    {
                        var id = S(a, "MDI_IDENT", 20);
                        if (id is null || !seen.Add(id) || a["LATITUDE_DD"] is null || a["LONGITUDE_DD"] is null) continue;
                        double lat = (double)a["LATITUDE_DD"]!, lon = (double)a["LONGITUDE_DD"]!;
                        if (lat is < 41 or > 57.5 || lon is < -96 or > -73) continue;
                        batch.Add(new MdiOccurrence
                        {
                            MdiId = id, Name = S(a, "NAME", 200), AllNames = S(a, "ALL_NAMES", 1000), Status = S(a, "STATUS", 60), Class = S(a, "CLASS", 60),
                            Primary = S(a, "PRIMARY_COMMODITIES", 300), Secondary = S(a, "SECONDARY_COMMODITIES", 300), District = S(a, "RGP_DISTRICT", 80),
                            Township = S(a, "TOWNSHIP", 80), Lat = Math.Round(lat, 6), Lon = Math.Round(lon, 6), InfoLink = S(a, "INFO_LINK", 300),
                            Shape = Gf.CreatePoint(new Coordinate(lon, lat)),
                        });
                        n++;
                        if (batch.Count >= 2000) await Flush();
                    }
                    break;
            }
            await Flush();
            db.ChangeTracker.AutoDetectChangesEnabled = true;
            var src = await db.GeoSources.FirstOrDefaultAsync(s => s.Key == key, ct) ?? db.GeoSources.Add(new GeoSource { Key = key }).Entity;
            src.Name = name; src.Url = $"{Service}/{layer}"; src.Publisher = Publisher; src.Licence = Licence;
            src.RetrievedUtc = DateTime.UtcNow; src.Rows = n;
            src.Note = key == "mdi" ? "Points from the inventory's own latitude/longitude (NAD83)." : "Lines simplified to about 50 m when loaded (the maps are about 1:250 000).";
            await db.SaveChangesAsync(ct);
            Cache.TryRemove(key, out _);
            return $"{name}: {n:N0} rows";
        }
        finally { db.ChangeTracker.AutoDetectChangesEnabled = true; Gate.Release(); }
    }

    /// <summary>Our colour group for a bedrock unit: Phanerozoic = "paleozoic"; otherwise keyword rules on the lead rock name (the text
    /// up to the first comma, colon or semicolon), since the rest lists minor rocks. Simple on purpose; the full text is in the popup.</summary>
    public static string GroupOf(string? rock, string? eon = null)
    {
        if ((eon ?? "").Contains("PHANEROZOIC", StringComparison.OrdinalIgnoreCase)) return "paleozoic";
        var r = (rock ?? "").ToLowerInvariant().Trim();
        var lead = r.Split([',', ';', ':'])[0];
        bool L(params string[] w) => w.Any(lead.Contains);
        if (r.StartsWith("marble, chert, iron formation") || L("iron formation", "taconite")) return "ironfm";
        if (L("ultramafic", "peridotite", "pyroxenite") && !L("gabbro", "diorite")) return "ultramafic";
        if (L("carbonatite", "syenite", "ijolite", "alkalic", "martison")) return "alkalic";
        if (L("gneiss", "migmatite", "tectonite")) return "gneiss";
        if (L("granit", "tonalite", "granodiorite", "monzon", "pegmatite", "porphyry", "potassium feldspar", "felsic to intermediate intrusive", "killarney", "murray"))
            return "granitic";
        if (L("rhyolit", "felsic")) return "felsicvolc";
        if (L("basalt", "metavolcanic", "flows", "dacitic", "andesitic", "komatiit", "volcanic")) return "maficvolc";
        if (L("gabbro", "diorite", "anorthosite", "norite", "sill", "dike", "amphibolite", "granophyre")) return "maficintr";
        if (L("limestone", "dolostone", "dolomite", "shale", "gypsum", "clay")) return "paleozoic";
        if (L("wacke", "sandstone", "snadstone", "argillite", "conglomerate", "siltstone", "arenite", "slate", "metasediment", "marble", "quartz", "carbonaceous", "sutton"))
            return "sediment";
        return "other";
    }

    // ---------- serving ----------
    sealed record Item(int I, Geometry G, Envelope E, string Json);
    sealed class Layer(List<Item> items, STRtree<Item> tree)
    {
        public List<Item> Items = items; public STRtree<Item> Tree = tree;
        public readonly System.Collections.Concurrent.ConcurrentDictionary<(int I, int Z), string> Coords = new();
    }
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Lazy<Task<Layer>>> Cache = new();

    static Task<Layer> LayerAsync(IServiceProvider sp, string key) => Cache.GetOrAdd(key, k => new Lazy<Task<Layer>>(async () =>
    {
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var items = new List<Item>();
        if (k == "bedrock")
            foreach (var b in await db.OgsBedrocks.AsNoTracking().ToListAsync())
                items.Add(new Item(b.Id, b.Shape!, b.Shape!.EnvelopeInternal, JsonSerializer.Serialize(new { id = b.Id, g = b.Group })));
        else if (k == "faults")
            foreach (var f in await db.OgsFaults.AsNoTracking().ToListAsync())
                items.Add(new Item(f.Id, f.Shape!, f.Shape!.EnvelopeInternal, JsonSerializer.Serialize(new { id = f.Id, t = f.Feature, l = f.Label })));
        else
        {
            var i = 0;
            foreach (var m in await db.MdiOccurrences.AsNoTracking().ToListAsync())
                items.Add(new Item(i++, m.Shape!, m.Shape!.EnvelopeInternal, JsonSerializer.Serialize(new
                {
                    id = m.MdiId, n = m.Name, s = m.Status, c = m.Primary, c2 = m.Secondary, tw = m.Township, link = m.InfoLink,
                    big = m.Status is "Producing Mine" or "Past Producing Mine" or "Deposit" or "Past Producing Mine (Low Tonnage)",
                })));
        }
        var tree = new STRtree<Item>();
        foreach (var it in items) tree.Insert(it.E, it);
        tree.Build();
        return new Layer(items, tree);
    })).Value;

    /// <summary>One layer's features in a box, as GeoJSON text: simplified to the zoom, tiny pieces left out, capped.</summary>
    static async Task<string> FeaturesAsync(IServiceProvider sp, string key, Envelope box, int z)
    {
        var layer = await LayerAsync(sp, key);
        z = Math.Clamp(z, 4, 14);
        var px = 360.0 / (256 * Math.Pow(2, z));            // degrees per pixel (longitude)
        var found = layer.Tree.Query(box);
        var sb = new StringBuilder("{\"type\":\"FeatureCollection\",\"features\":[");
        int n = 0, cap = key == "mdi" ? 6000 : 15000;
        foreach (var it in found)
        {
            if (key == "mdi")
            {
                if (z < 8 && !it.Json.Contains("\"big\":true")) continue;   // province scale: mines and deposits only
            }
            else if (Math.Max(it.E.Width, it.E.Height) < px * (key == "faults" ? 6 : 3)) continue;
            var coords = key == "mdi" ? Pt(it.G) : layer.Coords.GetOrAdd((it.I, z), _ => Coords(TopologyPreservingSimplifier.Simplify(it.G, z >= 13 ? 0 : px * 0.8)));
            if (coords.Length == 0) continue;
            if (n++ > 0) sb.Append(',');
            sb.Append("{\"type\":\"Feature\",\"properties\":").Append(it.Json).Append(",\"geometry\":").Append(coords).Append('}');
            if (n >= cap) break;
        }
        sb.Append("],\"capped\":").Append(n >= cap ? "true" : "false").Append('}');
        return sb.ToString();
    }

    static string Pt(Geometry g) => $"{{\"type\":\"Point\",\"coordinates\":[{F(g.Coordinate.X)},{F(g.Coordinate.Y)}]}}";
    static string F(double v) => Math.Round(v, 5).ToString(CultureInfo.InvariantCulture);
    static string Coords(Geometry g)
    {
        string Line(Coordinate[] cs) => "[" + string.Join(",", cs.Select(c => $"[{F(c.X)},{F(c.Y)}]")) + "]";
        string Poly(Polygon p) => "[" + string.Join(",", new[] { Line(p.Shell.Coordinates) }.Concat(p.Holes.Select(h => Line(h.Coordinates)))) + "]";
        var polys = Enumerable.Range(0, g.NumGeometries).Select(g.GetGeometryN).OfType<Polygon>().Where(p => !p.IsEmpty).ToList();
        if (polys.Count > 0) return $"{{\"type\":\"MultiPolygon\",\"coordinates\":[{string.Join(",", polys.Select(Poly))}]}}";
        var lines = Enumerable.Range(0, g.NumGeometries).Select(g.GetGeometryN).OfType<LineString>().Where(l => !l.IsEmpty).ToList();
        if (lines.Count > 0) return $"{{\"type\":\"MultiLineString\",\"coordinates\":[{string.Join(",", lines.Select(l => Line(l.Coordinates)))}]}}";
        return "";
    }

    public static void Map(WebApplication app)
    {
        // /api/geo/{bedrock|faults|mdi}?bbox=w,s,e,n&z=6 – signed-in partners and up (the demo sits behind a sign-in)
        app.MapGet("/api/geo/{key}", async (string key, string? bbox, int? z, HttpContext h) =>
        {
            if (!Layers.Any(l => l.Key == key)) return Results.NotFound();
            var b = (bbox ?? "").Split(',').Select(v => double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : double.NaN).ToArray();
            if (b.Length != 4 || b.Any(double.IsNaN)) return Results.BadRequest("bbox=w,s,e,n");
            var json = await FeaturesAsync(h.RequestServices, key, new Envelope(Math.Max(b[0], -96), Math.Min(b[2], -73), Math.Max(b[1], 41), Math.Min(b[3], 57.5)), z ?? 6);
            h.Response.Headers.CacheControl = "private, max-age=600";
            return Results.Text(json, "application/json");
        }).RequireAuthorization("DataRoom");

        // one bedrock polygon's full description (the click popup)
        app.MapGet("/api/geo/bedrock/{id:int}", async (int id, AppDbContext db) =>
            await db.OgsBedrocks.AsNoTracking().Where(x => x.Id == id)
                .Select(x => new { x.TypeAll, x.UnitName, x.RockType, x.Strat, x.Eon, x.Era, x.Period, x.Province }).FirstOrDefaultAsync() is { } r
                ? Results.Json(r) : Results.NotFound()).RequireAuthorization("DataRoom");

        // where each layer came from (popups and the map's credits)
        app.MapGet("/api/geo/sources", async (AppDbContext db) =>
            Results.Json(await db.GeoSources.AsNoTracking().OrderBy(s => s.Id)
                .Select(s => new { s.Key, s.Name, s.Url, s.Publisher, s.Licence, retrieved = s.RetrievedUtc, s.Rows }).ToListAsync())).RequireAuthorization("DataRoom");
    }

    // ---------- the public service ----------
    static async Task<List<(JsonObject Attr, Geometry? G)>> QueryAsync(int layer, string fields, double? offset, CancellationToken ct, bool geometry = true)
    {
        var all = new List<(JsonObject, Geometry?)>();
        for (int start = 0; ; )
        {
            var p = new Dictionary<string, string>
            {
                ["where"] = "1=1", ["outFields"] = fields, ["returnGeometry"] = geometry ? "true" : "false", ["outSR"] = "4326", ["geometryPrecision"] = "5",
                ["orderByFields"] = "OBJECTID", ["f"] = "json", ["resultOffset"] = start.ToString(CultureInfo.InvariantCulture), ["resultRecordCount"] = "1000",
            };
            if (offset is { } o) p["maxAllowableOffset"] = o.ToString(CultureInfo.InvariantCulture);
            JsonObject d = null!;
            for (int attempt = 1; ; attempt++)   // the LIO server sometimes answers 504 for a moment: three tries, 5 s apart
            {
                try
                {
                    using var res = await Http.PostAsync($"{Service}/{layer}/query", new FormUrlEncodedContent(p), ct);
                    res.EnsureSuccessStatusCode();
                    d = JsonNode.Parse(await res.Content.ReadAsStringAsync(ct))!.AsObject();
                    break;
                }
                catch (Exception) when (attempt < 3 && !ct.IsCancellationRequested) { await Task.Delay(5000, ct); }
            }
            if (d["error"] is { } err) throw new InvalidOperationException("GeologyOntario: " + err.ToJsonString());
            var feats = d["features"]?.AsArray() ?? [];
            foreach (var f in feats) all.Add((f!["attributes"]!.AsObject(), geometry ? ToGeometry(f["geometry"]) : null));
            if (feats.Count == 0 || d["exceededTransferLimit"]?.GetValue<bool>() != true) break;
            start += feats.Count;
        }
        return all;
    }

    static Geometry? ToGeometry(JsonNode? g)
    {
        if (g is null) return null;
        List<Coordinate[]> Parts(string k) => (g[k]?.AsArray() ?? []).Select(r => r!.AsArray().Select(pt => new Coordinate((double)pt![0]!, (double)pt[1]!)).ToArray()).ToList();
        if (g["rings"] is not null) return Mlas.PolygonFromRings(Parts("rings").Select(r => r.Select(c => new[] { c.X, c.Y }).ToList()).ToList());
        var paths = Parts("paths").Where(p => p.Length >= 2).ToList();
        if (paths.Count == 0) return null;
        Geometry line = paths.Count == 1 ? Gf.CreateLineString(paths[0]) : Gf.CreateMultiLineString(paths.Select(p => Gf.CreateLineString(p)).ToArray());
        line.SRID = 4326;
        return line;
    }

    static string? S(JsonObject a, string k, int max)
    {
        var v = a.TryGetPropertyValue(k, out var x) && x is not null ? x.ToString().Trim() : "";
        return v.Length == 0 ? null : v.Length <= max ? v : v[..max];
    }
}
