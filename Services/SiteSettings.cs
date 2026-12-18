using System.Text.Json;
using System.Text.Json.Nodes;

namespace OreBrain.Services;

/// <summary>
/// The facts the pages repeat, kept in one place the owner edits on Admin › Site settings (copied from kirklandgold.com 2026-12-18;
/// its property figures – assessment total, area, claims, drill program – were left out). App_Data/site_settings.json holds only
/// what the owner has set; anything not set falls back to the default below. Every save first appends the old file to
/// site_settings_history.jsonl. GET /api/site-settings gives the same values to scripts. All of it is public information.
/// TODO: per highlight set (client name, logo, colours) these move to the HighlightSet table (ore-brain-plan.md §3).
/// </summary>
public static class SiteSettings
{
    public record Values(string SiteName, string Tagline, string Phone, string Email, string Address, string Contact)
    {
        public string PhoneTel => "tel:1" + new string(Phone.Where(char.IsDigit).ToArray()).TrimStart('1');
    }

    /// <summary>The fields the owner may set, with what they mean (the Admin form's rows, in order).</summary>
    public static readonly (string Key, string Label, string Hint)[] Fields =
    [
        ("siteName", "Site name", "Ore Brain"),
        ("tagline", "Tagline", "An AI map of Ontario's exploration record (placeholder)"),
        ("phone", "Phone", "blank = not shown"),
        ("email", "Email", "info@orebrain.ca (placeholder – no mailbox yet)"),
        ("address", "Mailing address", "blank = not shown"),
        ("contact", "Contact person", "blank = not shown"),
    ];

    static readonly object Gate = new();
    static (long stamp, Values v)? memo;

    static string Dir(IWebHostEnvironment env) => Path.Combine(env.ContentRootPath, "App_Data");
    static string FileOf(IWebHostEnvironment env) => Path.Combine(Dir(env), "site_settings.json");

    static JsonObject Saved(IWebHostEnvironment env)
    {
        try { if (File.Exists(FileOf(env))) return JsonNode.Parse(File.ReadAllText(FileOf(env)))!.AsObject(); } catch (JsonException) { }
        return new JsonObject();
    }

    static long Stamp(IWebHostEnvironment env) => File.Exists(FileOf(env)) ? File.GetLastWriteTimeUtc(FileOf(env)).Ticks : 0;

    /// <summary>The values now (re-read when the file changes).</summary>
    public static Values Get(IWebHostEnvironment env)
    {
        var stamp = Stamp(env);
        if (memo is { } m && m.stamp == stamp) return m.v;
        var s = Saved(env);
        string? Str(string k) => s[k] is JsonValue v && v.TryGetValue(out string? x) && !string.IsNullOrWhiteSpace(x) ? x.Trim() : null;
        var v = new Values(Str("siteName") ?? "Ore Brain", Str("tagline") ?? "An AI map of Ontario's exploration record",
            Str("phone") ?? "", Str("email") ?? "info@orebrain.ca", Str("address") ?? "", Str("contact") ?? "");
        memo = (stamp, v);
        return v;
    }

    /// <summary>What the owner has set (for the Admin form; blank = falls back).</summary>
    public static Dictionary<string, string> SavedText(IWebHostEnvironment env)
    {
        var s = Saved(env);
        return Fields.ToDictionary(f => f.Key, f => s[f.Key]?.ToString() ?? "");
    }

    /// <summary>Saves the owner's values (blank removes a value, so it falls back again). The old file is kept first.</summary>
    public static void Save(IWebHostEnvironment env, IDictionary<string, string?> form, string by)
    {
        lock (Gate)
        {
            var o = new JsonObject();
            foreach (var (key, _, _) in Fields)
                if (form.TryGetValue(key, out var val) && !string.IsNullOrWhiteSpace(val)) o[key] = val.Trim();
            o["savedAt"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
            o["by"] = by;
            var f = FileOf(env);
            if (File.Exists(f))
                File.AppendAllText(Path.Combine(Dir(env), "site_settings_history.jsonl"), JsonNode.Parse(File.ReadAllText(f))!.ToJsonString() + Environment.NewLine);
            File.WriteAllText(f, o.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            memo = null;
        }
    }

    static IWebHostEnvironment? appEnv;
    /// <summary>The values now, for the pages (the app's environment, kept when the route is mapped at start-up).</summary>
    public static Values Now => Get(appEnv ?? throw new InvalidOperationException("SiteSettings.MapSiteSettings was not called"));

    public static void MapSiteSettings(this WebApplication app)
    {
        appEnv = app.Environment;
        app.MapGet("/api/site-settings", (IWebHostEnvironment env, HttpContext http) =>
        {
            http.Response.Headers.CacheControl = "public, max-age=300";
            var v = Get(env);
            return Results.Json(new { siteName = v.SiteName, tagline = v.Tagline, phone = v.Phone, email = v.Email, address = v.Address, contact = v.Contact });
        });
    }
}
