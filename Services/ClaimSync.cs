using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using OreBrain.Data;

namespace OreBrain.Services;

/// <summary>
/// Daily claims sync (2026-12-24, Graham: "a system that checks once a day to sync the claims with the government").
/// Once a day, from 2 am Eastern (or at once when the last good sync is over 26 h old, e.g. the PC was off), it rebuilds the two copies of
/// Ontario MLAS that the site keeps: the holder map (Holders, App_Data\claim-holders.json.gz, used by Rank and grading) and the claim search list
/// (ClaimSearch, table MlasClaims). MLAS has no "last edited" date, and due dates and statuses change daily, so it is a full rebuild, not a count check.
/// Safety: if MLAS answers with over 10% fewer pieces than we hold, nothing is replaced (the province is half-down, not Ontario losing claims).
/// Each run is kept in App_Data\claim-sync.json (last 60) with what changed: new pieces, gone pieces, status and holder changes.
/// A failure is retried every 3 h; after two failures in a row the owners get one email a day (Smtp:To) until it works again.
/// Grades are NOT redone here (Grading.cs belongs to another session): the grading table keeps the holders it was built with.
/// Config: ClaimSync:Enabled (default true), ClaimSync:Hour (Eastern, default 2). Shown on Admin › Public map layers.
/// </summary>
public static class ClaimSync
{
    static readonly SemaphoreSlim Gate = new(1, 1);
    const string File_ = "claim-sync.json";
    static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true };

    static string PathOf(IWebHostEnvironment env) => Path.Combine(env.ContentRootPath, "App_Data", File_);
    public static JsonObject Load(IWebHostEnvironment env)
    {
        try { return JsonNode.Parse(File.ReadAllText(PathOf(env))) as JsonObject ?? []; } catch { return []; }
    }
    static void Save(IWebHostEnvironment env, JsonObject d)
    {
        var p = PathOf(env);
        File.WriteAllText(p + ".new", d.ToJsonString(Pretty));
        File.Move(p + ".new", p, true);
    }
    static DateTime? Utc(JsonNode? n) => n is not null && DateTime.TryParse((string?)n, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var t) ? t : null;
    static string Iso(DateTime t) => t.ToString("o", CultureInfo.InvariantCulture);

    /// <summary>The newest run, for the admin page.</summary>
    public static JsonObject? Last(IWebHostEnvironment env) => (Load(env)["runs"] as JsonArray)?.OfType<JsonObject>().LastOrDefault();

    /// <summary>Is a sync due now? Daily from the set hour (Eastern), or at once when the last good one is over 26 h old; after a failure wait 3 h.</summary>
    public static bool Due(IWebHostEnvironment env, IConfiguration cfg)
    {
        if (!cfg.GetValue("ClaimSync:Enabled", true)) return false;
        var d = Load(env);
        var now = DateTime.UtcNow;
        if (Utc(d["failedUtc"]) is { } f && now - f < TimeSpan.FromHours(3)) return false;
        var ok = Utc(d["okUtc"]);
        if (ok is null || now - ok > TimeSpan.FromHours(26)) return true;
        var east = SiteTime.ToEastern(now);
        return east.Hour >= cfg.GetValue("ClaimSync:Hour", 2) && SiteTime.ToEastern(ok.Value).Date < east.Date;
    }

    sealed record Piece(string Status, string Holders);

    static async Task<Dictionary<string, Piece>> SnapshotAsync(string cs, CancellationToken ct)
    {
        var all = new Dictionary<string, Piece>(StringComparer.Ordinal);
        await using var cn = new SqlConnection(cs);
        await cn.OpenAsync(ct);
        await using var cmd = new SqlCommand("SELECT Kind, TenureId, Status, Holders FROM MlasClaims", cn) { CommandTimeout = 600 };
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            all[r.GetString(0) + ":" + r.GetString(1)] = new(r.IsDBNull(2) ? "" : r.GetString(2), r.IsDBNull(3) ? "" : r.GetString(3));
        return all;
    }

    /// <summary>One sync: safety count, holder map, claim search list, change summary. Returns the run record (also saved).</summary>
    public static async Task<JsonObject> RunAsync(AppDbContext db, IWebHostEnvironment env, string why, CancellationToken ct = default)
    {
        var run = new JsonObject { ["utc"] = Iso(DateTime.UtcNow), ["why"] = why };
        if (!await Gate.WaitAsync(0, ct)) { run["result"] = "skipped: a sync is already running"; return run; }
        var t0 = DateTime.UtcNow;
        try
        {
            var cs = db.Database.GetConnectionString()!;
            int live = 0;
            foreach (var layer in new[] { 1, 3, 5, 4 }) live += await Mlas.CountAsync(layer, "1=1", ct);
            var before = await SnapshotAsync(cs, ct);
            run["mlas"] = live; run["before"] = before.Count;
            if (before.Count > 0 && live < before.Count * 0.9)
                throw new InvalidOperationException($"MLAS lists {live:N0} pieces, over 10% fewer than our {before.Count:N0}; nothing was replaced.");

            run["holders"] = await Holders.BuildAsync(db, env, ct);
            var built = await ClaimSearch.BuildAsync(db, ct);
            run["claimSearch"] = built;
            if (built.Contains("already running")) throw new InvalidOperationException(built);

            var after = await SnapshotAsync(cs, ct);
            int added = 0, gone = 0, status = 0, holder = 0;
            foreach (var (k, p) in after)
                if (!before.TryGetValue(k, out var o)) added++;
                else { if (o.Status != p.Status) status++; if (o.Holders != p.Holders) holder++; }
            foreach (var k in before.Keys) if (!after.ContainsKey(k)) gone++;
            run["after"] = after.Count;
            run["changes"] = new JsonObject { ["new"] = added, ["gone"] = gone, ["status"] = status, ["holder"] = holder };
            run["result"] = "ok";
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            run["result"] = "failed";
            run["error"] = ex.Message;
        }
        finally { Gate.Release(); }
        run["minutes"] = Math.Round((DateTime.UtcNow - t0).TotalMinutes, 1);

        var d = Load(env);
        var runs = d["runs"] as JsonArray ?? [];
        d.Remove("runs");
        runs.Add(run);
        while (runs.Count > 60) runs.RemoveAt(0);
        d["runs"] = runs;
        if ((string?)run["result"] == "ok") { d["okUtc"] = run["utc"]?.DeepClone(); d.Remove("failedUtc"); d["failsInRow"] = 0; }
        else { d["failedUtc"] = Iso(DateTime.UtcNow); d["failsInRow"] = ((int?)d["failsInRow"] ?? 0) + 1; }
        Save(env, d);
        return run;
    }

    /// <summary>Plain-language line for the admin page.</summary>
    public static string Describe(JsonObject run)
    {
        var when = Utc(run["utc"]) is { } t ? SiteTime.ToEastern(t).ToString("yyyy-MM-dd HH:mm 'Eastern'") : "?";
        if ((string?)run["result"] != "ok") return $"{when}: FAILED – {(string?)run["error"] ?? (string?)run["result"]}. The old copy is kept; it tries again in 3 hours.";
        var c = run["changes"];
        return $"{when}: {(int?)run["after"]:N0} pieces ({(int?)c?["new"]:N0} new, {(int?)c?["gone"]:N0} gone, {(int?)c?["status"]:N0} changed status, {(int?)c?["holder"]:N0} changed holder), {(double?)run["minutes"]} min.";
    }

    /// <summary>The timer's pass: sync if due, then tell the owners about repeated failures (once a day).</summary>
    public static async Task PassAsync(IServiceProvider sp, IWebHostEnvironment env, IConfiguration cfg, EnquiryMail mail, ILogger log)
    {
        if (!Due(env, cfg)) return;
        JsonObject run;
        using (var scope = sp.CreateScope())
            run = await RunAsync(scope.ServiceProvider.GetRequiredService<AppDbContext>(), env, "daily", CancellationToken.None);
        log.LogInformation("Claim sync: {Line}", Describe(run));

        var d = Load(env);
        if ((int?)d["failsInRow"] >= 2 && mail.Configured && (Utc(d["mailedUtc"]) is not { } m || DateTime.UtcNow - m > TimeSpan.FromHours(23)))
        {
            var ok = Utc(d["okUtc"]);
            var body = "The daily claims sync with Ontario MLAS has failed " + (int?)d["failsInRow"] + " times in a row.\n\n" +
                       "Last error: " + (string?)run["error"] + "\n" +
                       "Last good sync: " + (ok is null ? "never" : SiteTime.ToEastern(ok.Value).ToString("MMMM d, yyyy h:mm tt") + " Eastern") + "\n\n" +
                       "The site keeps showing the last good copy. It tries again every 3 hours; this email comes at most once a day.\n" +
                       "Admin › Public map layers shows each run and has the build buttons.";
            if (await mail.SendTextAsync([SiteMail.To(cfg)], "Claims sync failing – Ore Brain", body))
            { d["mailedUtc"] = Iso(DateTime.UtcNow); Save(env, d); }
        }
    }
}

/// <summary>Every hour: <see cref="ClaimSync.PassAsync"/> (daily MLAS claims sync).</summary>
public class ClaimSyncService(IServiceProvider sp, IWebHostEnvironment env, IConfiguration cfg, EnquiryMail mail, ILogger<ClaimSyncService> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        try { await Task.Delay(TimeSpan.FromMinutes(5), stop); } catch (OperationCanceledException) { return; }
        while (!stop.IsCancellationRequested)
        {
            try { await ClaimSync.PassAsync(sp, env, cfg, mail, log); }
            catch (Exception e) { log.LogError(e, "Claim sync pass failed"); }
            try { await Task.Delay(TimeSpan.FromHours(1), stop); } catch (OperationCanceledException) { return; }
        }
    }
}
