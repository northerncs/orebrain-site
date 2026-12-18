using System.Text.Json;
using System.Text.Json.Serialization;
using OreBrain.Data;

namespace OreBrain.Services;

/// <summary>
/// The guided tours (owner 2026-10-19/20): one list in App_Data\tours.json, read by the Ore Brain map's tour catalogue (/map)
/// and by the tour pages (/tours, /tours/{slug}, owner 2026-10-20: "for SEO can we have nicer URLs for the tours").
/// Each tour and stop has an audience (public, partner, owner); a stop with publicOnly is the Public view's own version of a
/// partner stop. The server trims the list to the visitor's level, so text above it never reaches the page – not even hidden.
/// App_Data is never served as a file. Tours made in the browser (the four views, the 3D overview, the AI holes) stay in /map.
/// </summary>
public sealed class Tours(IWebHostEnvironment env)
{
    public record Stop(string? Ch, string T, string Q, string? P, string? Img, string? Cap, string? Src, string Audience, bool PublicOnly, bool Targets,
                       string? Href = null, string? Big = null);   // href: the source's link; big: the full-size photo
    public record Tour(string Id, string Slug, string[] Aliases, int Order, string Group, string Title, string Audience, string Blurb,
                       string? SeoTitle, string? SeoDescription, Stop[] Stops, string[]? Only = null)
    {
        /// <summary>A tour made for one investor (or a few): their sign-in emails (owner 2026-11-05, "a tour JUST for one investor
        /// not ALL investors … taylored ones"). Such a tour is in no general list – /tours, the sitemap, /m, the questions –
        /// only in /map for those investors when signed in, and for owners (<see cref="ForUser"/>).</summary>
        public bool Private => Only is { Length: > 0 };
        public Audience Level => Tours.LevelOf(Audience);
        public string Url => "/tours/" + Slug;
        public string MapUrl => "/map/tour/" + Slug;   // (owner 2026-10-24: each tour its own address; /map?tour=<id> still works)
    }
    record File_(Tour[] Tours);

    static readonly JsonSerializerOptions Read = new() { PropertyNameCaseInsensitive = true };
    readonly string path = Path.Combine(env.ContentRootPath, "App_Data", "tours.json");
    (DateTime Stamp, Tour[] All) cache = (DateTime.MinValue, []);

    // (any case; a label that isn't public, partner or owner – a typo – is Owner, never Public: audit A6, 2026-10-22)
    public static Audience LevelOf(string? a) => (a ?? "").Trim().ToLowerInvariant() switch
        { "" or "public" => Data.Audience.Public, "partner" => Data.Audience.DataRoom, _ => Data.Audience.Internal };

    /// <summary>Every tour, as in the file (reloaded when the file changes).</summary>
    public Tour[] All()
    {
        var stamp = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
        if (stamp != cache.Stamp)
        {
            var f = stamp == DateTime.MinValue ? null : JsonSerializer.Deserialize<File_>(File.ReadAllText(path), Read);
            cache = (stamp, (f?.Tours ?? []).OrderBy(t => t.Order).ToArray());
        }
        return cache.All;
    }

    /// <summary>Read the file again on the next call (after the tour editor saves it: Services/TourEditor.cs).</summary>
    public void Reload() => cache = (DateTime.MinValue, []);

    /// <summary>True when this text reads as a tours file every tour and stop of which the pages can use.</summary>
    public static bool Readable(string json)
    {
        try
        {
            var f = JsonSerializer.Deserialize<File_>(json, Read);
            return f?.Tours is { } ts && ts.All(t => t.Id is not null && t.Slug is not null && t.Aliases is not null && t.Title is not null
                && t.Stops is not null && t.Stops.All(s => s is not null && s.T is not null && s.Q is not null));
        }
        catch (JsonException) { return false; }
    }

    /// <summary>The tours this level may see, each with only the stops for this level. Never the tours made for one investor.</summary>
    public Tour[] For(Audience level) => Trim(All().Where(t => !t.Private && t.Level <= level), level);

    static Tour[] Trim(IEnumerable<Tour> ts, Audience level) => ts
        .Select(t => t with { Stops = t.Stops.Where(s => LevelOf(s.Audience) <= level && !(s.PublicOnly && level > Data.Audience.Public)).ToArray() })
        .Where(t => t.Stops.Length > 0).ToArray();

    /// <summary><see cref="For"/> plus the tours made for this signed-in investor (their stops capped at the Investor view), or
    /// every such tour for the Owner view. <paramref name="who"/>: the visitor's sign-in name and email (any of them may match).</summary>
    public Tour[] ForUser(Audience level, IEnumerable<string?> who)
    {
        var mine = new HashSet<string>(who.Where(w => !string.IsNullOrWhiteSpace(w)).Select(w => w!.Trim()), StringComparer.OrdinalIgnoreCase);
        var priv = level >= Data.Audience.Internal ? All().Where(t => t.Private)
                 // (a draft – "Owners only" – stays with the owners even when it names the investor)
                 : level >= Data.Audience.DataRoom && mine.Count > 0 ? All().Where(t => t.Private && t.Level <= Data.Audience.DataRoom && t.Only!.Any(mine.Contains))
                 : [];
        return For(level).Concat(Trim(priv, level >= Data.Audience.Internal ? level : Data.Audience.DataRoom)).OrderBy(t => t.Order).ToArray();
    }

    /// <summary>A tour by its slug, id or an old id (null when this level may not see it).</summary>
    public Tour? Find(string key, Audience level) => For(level).FirstOrDefault(t =>
        string.Equals(t.Slug, key, StringComparison.OrdinalIgnoreCase) || string.Equals(t.Id, key, StringComparison.OrdinalIgnoreCase)
        || t.Aliases.Contains(key, StringComparer.OrdinalIgnoreCase));

    /// <summary>The list for /map's script: what the tour engine reads (t, q, p, ch, img, cap, src, targets), trimmed to the level.</summary>
    /// <param name="who">the signed-in visitor's names (see <see cref="ForUser"/>); null: no tours made for one investor</param>
    public string Js(Audience level, IEnumerable<string?>? who = null) => JsonSerializer.Serialize((who is null ? For(level) : ForUser(level, who)).Select(t => new
    {
        id = t.Id, slug = t.Slug, aliases = t.Aliases, order = t.Order, title = t.Title, blurb = t.Blurb,
        // (a tour made for one investor: its own heading – "Made for you" for them; owners see who it is for)
        group = !t.Private ? t.Group : level >= Data.Audience.Internal ? "For one investor – " + string.Join(", ", t.Only!) : "Made for you",
        partner = t.Level == Data.Audience.DataRoom || (t.Private && level < Data.Audience.Internal), owner = t.Level == Data.Audience.Internal && !t.Private,
        stops = t.Stops.Select(s => new { s.Ch, s.T, s.Q, s.P, s.Img, s.Cap, s.Src, s.Href, s.Big, targets = s.Targets ? true : (bool?)null }),
    }), new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.Default,   // (escapes <, >, & – safe inside a <script>)
    });
}
