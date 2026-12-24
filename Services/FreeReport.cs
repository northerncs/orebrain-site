using System.Globalization;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using OreBrain.Data;

namespace OreBrain.Services;

/// <summary>"Free report on your property" (2026-12-23, Graham: "a great way to get emails. People enter their property, it runs a PDF and sends them a link").
/// Page /free-report (Pages/FreeReport.cshtml, ob-lead.js): name, email, company, claim numbers or a pin, an UNticked news box (CASL: the report they asked for
/// is fine to send; anything else needs that tick, and every email carries an unsubscribe link). The report is made in the background with the public rule
/// (RankProperty.BuildPublicAsync: checked results only), saved as App_Data/lead-reports/{token}.json and shown at /r/{token} (Pages/LeadReport.cshtml, drawn by
/// ob-rank.js; "Save as PDF" = the browser's print). The person gets the link by email; Smtp:To gets a lead notice. Admin › Leads lists them.
/// OFF for the public until Graham opens it (App_Data/free-report-access.json, button on /free-report; Admins can always use it), and mail must be set up.
/// Guards: honeypot, 1-minute cookie, at most 3 a day per email, 5 per IP, 60 in all; one report is made at a time (PublicGate).
/// Table dbo.ReportLeads is made on first use (runtime plain SQL, like ClientSites).</summary>
public static class FreeReport
{
    const int PerEmail = 3, PerIp = 5, PerDay = 60;
    static bool made;
    static readonly SemaphoreSlim MakeGate = new(1, 1);

    public sealed class Lead
    {
        public int Id { get; set; } public string Token { get; set; } = ""; public DateTime CreatedUtc { get; set; }
        public string Name { get; set; } = ""; public string Email { get; set; } = ""; public string? Company { get; set; }
        public string Query { get; set; } = ""; public double RadiusKm { get; set; } public bool News { get; set; } public string? Ip { get; set; }
        public string Status { get; set; } = "queued"; public string? Error { get; set; } public DateTime? MadeUtc { get; set; } public DateTime? EmailedUtc { get; set; }
        public int Views { get; set; } public string? Grade { get; set; } public string? Place { get; set; }
    }

    static async Task EnsureAsync(AppDbContext db)
    {
        if (made) return;
        await db.Database.ExecuteSqlRawAsync("IF OBJECT_ID('dbo.ReportLeads') IS NULL CREATE TABLE dbo.ReportLeads (" +
            "Id int IDENTITY PRIMARY KEY, Token char(22) NOT NULL UNIQUE, CreatedUtc datetime2 NOT NULL, Name nvarchar(120) NOT NULL, Email nvarchar(200) NOT NULL, " +
            "Company nvarchar(160) NULL, Query nvarchar(600) NOT NULL, RadiusKm float NOT NULL, News bit NOT NULL, Ip nvarchar(60) NULL, Status nvarchar(20) NOT NULL, " +
            "Error nvarchar(400) NULL, MadeUtc datetime2 NULL, EmailedUtc datetime2 NULL, Views int NOT NULL DEFAULT 0, Grade nvarchar(4) NULL, Place nvarchar(200) NULL)");
        made = true;
    }

    // ---------- the public switch (like RankProperty's) ----------
    static string AccessFile(IWebHostEnvironment env) => Path.Combine(env.ContentRootPath, "App_Data", "free-report-access.json");
    public static bool Open(IWebHostEnvironment env)
    {
        try { return File.Exists(AccessFile(env)) && JsonDocument.Parse(File.ReadAllText(AccessFile(env))).RootElement.GetProperty("open").GetBoolean(); }
        catch (Exception e) when (e is JsonException or IOException or KeyNotFoundException or InvalidOperationException) { return false; }
    }
    public static bool Allowed(System.Security.Claims.ClaimsPrincipal u, IWebHostEnvironment env) => u.IsInRole(Seeder.AdminRole) || Open(env);
    static void SetOpen(IWebHostEnvironment env, bool open, string by)
    {
        var line = JsonSerializer.Serialize(new { open, by, at = DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) });
        File.WriteAllText(AccessFile(env), line);
        File.AppendAllText(Path.Combine(env.ContentRootPath, "App_Data", "free-report-access-history.jsonl"), line + Environment.NewLine);
    }

    static string Dir(IWebHostEnvironment env) { var d = Path.Combine(env.ContentRootPath, "App_Data", "lead-reports"); Directory.CreateDirectory(d); return d; }
    static string ReportFile(IWebHostEnvironment env, string token) => Path.Combine(Dir(env), token + ".json");
    static bool GoodToken(string? t) => t is { Length: 22 } && t.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
    static string NewToken() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(16)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    static string Base(IConfiguration cfg, HttpRequest r) => r.Host.Host is "localhost" or "127.0.0.1" or "::1" ? $"{r.Scheme}://{r.Host}" : (cfg["Site:BaseUrl"] ?? $"{r.Scheme}://{r.Host}").TrimEnd('/');

    /// <summary>Null when the question can make a report, else what to tell the person.</summary>
    static string? Check(string q)
    {
        if (RankProperty.ParsePoint(q) is { } p) return p.Lat is < 41.5 or > 57 || p.Lon is < -95.5 or > -74 ? "That point is not in Ontario." : null;
        var ids = RankProperty.ParseIds(q);
        if (ids.Count == 0) return "Type claim numbers (leases as LEA-108929, patents as PAT-…), or a latitude and longitude, or drop a pin on the map.";
        return ids.Count > 60 ? "At most 60 claims in one report." : null;
    }

    public static void Map(WebApplication app)
    {
        app.MapPost("/free-report/access", async (HttpContext h, IWebHostEnvironment env, Microsoft.AspNetCore.Antiforgery.IAntiforgery af) =>
        {
            if (!await af.IsRequestValidAsync(h)) return Results.BadRequest();
            SetOpen(env, (await h.Request.ReadFormAsync())["open"] == "1", h.User.Identity?.Name ?? "?");
            return Results.Redirect("/free-report");
        }).RequireAuthorization("Admin");

        app.MapPost("/api/free-report", async (HttpContext h, AppDbContext db, IWebHostEnvironment env, IConfiguration cfg, EnquiryMail mail,
            IServiceScopeFactory scopes, Microsoft.AspNetCore.Antiforgery.IAntiforgery af, ILoggerFactory lf) =>
        {
            if (!Allowed(h.User, env)) return Results.Json(new { error = "Free reports are not open yet." }, statusCode: 403);
            if (!await af.IsRequestValidAsync(h)) return Results.Json(new { error = "The form timed out. Reload the page and try again." }, statusCode: 400);
            var f = await h.Request.ReadFormAsync();
            if (!string.IsNullOrEmpty(f["website"])) return Results.Json(new { ok = true, token = (string?)null });   // honeypot: a bot, pretend it worked
            string name = f["name"].ToString().Trim(), email = f["email"].ToString().Trim(), company = f["company"].ToString().Trim(), q = f["q"].ToString().Trim();
            var km = double.TryParse(f["r"], NumberStyles.Float, CultureInfo.InvariantCulture, out var rr) ? Math.Clamp(rr, 0.5, 5) : 1;
            if (name.Length is 0 or > 120) return Results.Json(new { error = "Please give your name." }, statusCode: 400);
            if (email.Length > 200 || !MailAddress.TryCreate(email, out var addr) || !addr.Host.Contains('.')) return Results.Json(new { error = "Please give a working email address: the report link goes there." }, statusCode: 400);
            if (company.Length > 160 || q.Length > 600) return Results.Json(new { error = "That is too long." }, statusCode: 400);
            if (Check(q) is { } why) return Results.Json(new { error = why }, statusCode: 400);
            var admin = h.User.IsInRole(Seeder.AdminRole);
            if (!admin && h.Request.Cookies.ContainsKey("ob_fr")) return Results.Json(new { error = "We are already making a report for you. Please wait a minute before asking for another." }, statusCode: 429);
            await EnsureAsync(db);
            var ip = h.Connection.RemoteIpAddress?.ToString();
            var since = DateTime.UtcNow.AddDays(-1);
            if (!admin)
            {
                var counts = await db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS Value FROM ReportLeads WHERE CreatedUtc > {0} AND Email = {1} UNION ALL SELECT COUNT(*) FROM ReportLeads WHERE CreatedUtc > {0} AND Ip = {2} UNION ALL SELECT COUNT(*) FROM ReportLeads WHERE CreatedUtc > {0}",
                    since, email, ip ?? "").ToListAsync();
                if (counts[0] >= PerEmail || counts[1] >= PerIp) return Results.Json(new { error = "That is the most free reports we can make for you today. Please try again tomorrow, or contact us." }, statusCode: 429);
                if (counts[2] >= PerDay) return Results.Json(new { error = "We have made a lot of free reports today. Please try again tomorrow, or contact us." }, statusCode: 429);
            }
            var token = NewToken();
            await db.Database.ExecuteSqlRawAsync("INSERT INTO ReportLeads (Token, CreatedUtc, Name, Email, Company, Query, RadiusKm, News, Ip, Status) VALUES ({0},{1},{2},{3},{4},{5},{6},{7},{8},'queued')",
                token, DateTime.UtcNow, name, email, company.Length == 0 ? DBNull.Value : company, q, km, f["news"] == "1", ip ?? (object)DBNull.Value);
            h.Response.Cookies.Append("ob_fr", "1", new CookieOptions { MaxAge = TimeSpan.FromMinutes(1), HttpOnly = true, SameSite = SameSiteMode.Lax, Secure = h.Request.IsHttps });
            var link = Base(cfg, h.Request) + "/r/" + token;
            var log = lf.CreateLogger("FreeReport");
            _ = Task.Run(() => MakeAsync(token, link, scopes, env, log));
            return Results.Json(new { ok = true, token, mailReady = mail.Configured });
        });

        // the report itself, for /r/{token}: 202 while it is being made
        app.MapGet("/api/free-report/{token}", async (string token, AppDbContext db, IWebHostEnvironment env, HttpContext h) =>
        {
            h.Response.Headers.CacheControl = "private, no-store";
            if (!GoodToken(token)) return Results.NotFound();
            await EnsureAsync(db);
            var lead = (await db.Database.SqlQueryRaw<Lead>("SELECT * FROM ReportLeads WHERE Token = {0}", token).ToListAsync()).FirstOrDefault();
            if (lead is null) return Results.NotFound(new { error = "No report at this link." });
            if (lead.Status == "failed") return Results.Json(new { error = lead.Error ?? "The report could not be made." });
            if (lead.Status != "done" || !File.Exists(ReportFile(env, token))) return Results.Json(new { status = lead.Status }, statusCode: 202);
            if (!h.User.IsInRole(Seeder.AdminRole)) await db.Database.ExecuteSqlRawAsync("UPDATE ReportLeads SET Views = Views + 1 WHERE Token = {0}", token);
            return Results.Text(await File.ReadAllTextAsync(ReportFile(env, token)), "application/json");
        });

        // unsubscribe: a click from any email turns the news tick off (no sign-in, the token is the key)
        app.MapGet("/free-report/unsubscribe/{token}", async (string token, AppDbContext db) =>
        {
            if (GoodToken(token)) { await EnsureAsync(db); await db.Database.ExecuteSqlRawAsync("UPDATE ReportLeads SET News = 0 WHERE Email = (SELECT Email FROM ReportLeads WHERE Token = {0})", token); }
            return Results.Content("<!DOCTYPE html><meta charset=utf-8><meta name=robots content=noindex><title>Unsubscribed</title><body style=\"font-family:Segoe UI,Arial;max-width:560px;margin:60px auto\"><h1>You're unsubscribed</h1><p>We won't send you news from Ore Brain. Your report link still works.</p><p><a href=\"/\">orebrain.ca</a></p>", "text/html");
        });
    }

    /// <summary>Makes the report (one at a time), saves it, emails the person the link and tells Smtp:To about the lead.</summary>
    static async Task MakeAsync(string token, string link, IServiceScopeFactory scopes, IWebHostEnvironment env, ILogger log)
    {
        await MakeGate.WaitAsync();
        try
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var mail = scope.ServiceProvider.GetRequiredService<EnquiryMail>();
            var cfg = scope.ServiceProvider.GetRequiredService<IConfiguration>();
            var lead = (await db.Database.SqlQueryRaw<Lead>("SELECT * FROM ReportLeads WHERE Token = {0}", token).ToListAsync()).First();
            await db.Database.ExecuteSqlRawAsync("UPDATE ReportLeads SET Status = 'making' WHERE Token = {0}", token);
            JsonNode node;
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(4));
                var rep = await RankProperty.BuildPublicAsync(lead.Query, db, env, log, cts.Token, lead.RadiusKm);
                node = JsonNode.Parse(JsonSerializer.Serialize(rep, new JsonSerializerOptions(JsonSerializerDefaults.Web)))!;
                node["test"] = false; node["lead"] = true;
            }
            catch (Exception e)
            {
                var msg = e.GetType().Name == "BadInput" ? e.Message : "The province's claims service or our database did not answer in time. We'll look at it and send your report.";
                log.LogWarning(e, "Free report {Token} failed", token);
                await db.Database.ExecuteSqlRawAsync("UPDATE ReportLeads SET Status = 'failed', Error = {1} WHERE Token = {0}", token, msg.Length > 400 ? msg[..400] : msg);
                await Notify(mail, cfg, lead, link, "failed: " + msg);
                return;
            }
            await File.WriteAllTextAsync(ReportFile(env, token), node.ToJsonString());
            string? grade = node["rating"]?["grade"]?.GetValue<string>();
            var place = string.Join(" · ", new[] { node["township"]?.GetValue<string>(), node["asked"]?.GetValue<string>() }.Where(s => !string.IsNullOrEmpty(s)));
            await db.Database.ExecuteSqlRawAsync("UPDATE ReportLeads SET Status = 'done', MadeUtc = {1}, Grade = {2}, Place = {3} WHERE Token = {0}",
                token, DateTime.UtcNow, grade ?? (object)DBNull.Value, place.Length > 200 ? place[..200] : place);

            var unsub = link.Replace("/r/" + token, "/free-report/unsubscribe/" + token);
            var (text, html) = new EmailLayout("Your free property report", "Your Ore Brain report is ready")
            {
                Why = "You got this email because you asked for a free property report on orebrain.ca. " + (lead.News ? "You also asked for news from Ore Brain. " : "We won't email you again unless you ask. ") +
                      "Unsubscribe: " + unsub,
            }
                .Text($"Hello {lead.Name}, here is the report you asked for: {(place.Length > 0 ? place : lead.Query)}.")
                .Button(link, "Open your report", "Use \"Print / save as PDF\" on the page to keep a PDF copy.")
                .Text("It is built from Ontario's public records (claims, mineral showings, drill holes, assessment reports, geology), each line with its source. It is a first draft for evaluation only, not a qualified person's opinion or advice to buy or sell.")
                .Text("Want your properties on Ore Brain's 3D map with every record behind them? Just reply to this email.")
                .Build();
            if (await mail.SendTextAsync([lead.Email], "Your Ore Brain property report", text, (cfg["Smtp:To"] ?? "").Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault(), "Ore Brain", html))
                await db.Database.ExecuteSqlRawAsync("UPDATE ReportLeads SET EmailedUtc = {1} WHERE Token = {0}", token, DateTime.UtcNow);
            await Notify(mail, cfg, lead, link, grade is null ? "made (no grade)" : "made, grade " + grade);
        }
        catch (Exception e) { log.LogError(e, "Free report {Token}", token); }
        finally { MakeGate.Release(); }
    }

    static async Task Notify(EnquiryMail mail, IConfiguration cfg, Lead l, string link, string what)
    {
        var to = (cfg["Smtp:To"] ?? "").Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var (text, html) = new EmailLayout("New lead · free property report", string.IsNullOrWhiteSpace(l.Company) ? l.Name : $"{l.Name}, {l.Company}")
            { Why = "You got this because someone asked for a free property report on orebrain.ca. Reply to answer them." }
            .Rows(new EmailRow("Email", l.Email, "mailto:" + l.Email), new("Asked about", l.Query), new("Report", what, link), new("News from us", l.News ? "Yes, ticked" : "No"))
            .Build();
        await mail.SendTextAsync(to, "Lead: free report for " + l.Name, text, l.Email, l.Name, html);
    }

    /// <summary>For Admin › Leads.</summary>
    public static async Task<List<Lead>> AllAsync(AppDbContext db)
    {
        await EnsureAsync(db);
        return await db.Database.SqlQueryRaw<Lead>("SELECT * FROM ReportLeads ORDER BY Id DESC").ToListAsync();
    }
}
