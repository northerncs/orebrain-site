using System.Security.Claims;
using OreBrain.Data;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.EntityFrameworkCore;

// Ore Brain (orebrain.ca). Start-up copied from kirklandgold.com's Program.cs on 2026-12-18 and cut down to what was kept
// (Knowledge Base\2026-12-18-site-setup.md): sign-in levels, user admin, "? Ask" requests, visit tracking, saved views, tours,
// site settings, security headers. The whole site is noindex until Graham says otherwise.

// BOOT ERROR: a crash on start shows on IIS only as "500.30 – app failed to start"; write the real error to App_Data/boot-error.txt.
var bootErrorFile = Path.Combine(AppContext.BaseDirectory, "App_Data", "boot-error.txt");
try { if (File.Exists(bootErrorFile)) File.Delete(bootErrorFile); } catch (IOException) { } catch (UnauthorizedAccessException) { }
AppDomain.CurrentDomain.UnhandledException += (_, e) =>
{
    try { Directory.CreateDirectory(Path.GetDirectoryName(bootErrorFile)!); File.WriteAllText(bootErrorFile, $"{DateTime.UtcNow:o}\n{e.ExceptionObject}"); }
    catch (IOException) { } catch (UnauthorizedAccessException) { }
};

var builder = WebApplication.CreateBuilder(args);
OreBrain.Services.FileLogProvider.Add(builder);   // warnings + errors to App_Data/logs/orebrain-yyyyMMdd.log, 30 days (going-live plan, 2026-12-25)
var cfg = builder.Configuration;
// DEV OWNER / DEV AUTO LOGIN (development runs from the source folder only) – see Services/DevOwner.cs
var devOwner = OreBrain.Services.DevOwner.Configure(builder);

// Database: SQL Server only (dev: orebrain_dev on this PC's default instance, integrated security – appsettings.Development.json;
// a server gets ConnectionStrings__SqlServer from its own web.config environment variables, never from appsettings.json).
builder.Services.AddDbContext<AppDbContext>(o => o.UseSqlServer(cfg.GetConnectionString("SqlServer")
    ?? throw new InvalidOperationException("ConnectionStrings:SqlServer is not set"), x => x.UseNetTopologySuite()));   // geography columns

builder.Services.AddIdentity<IdentityUser, IdentityRole>(o =>
    {
        o.Password.RequiredLength = OreBrain.Services.PasswordRules.MinLength;   // length only – see Services/PasswordRules.cs
        o.Password.RequireDigit = o.Password.RequireUppercase = o.Password.RequireLowercase = o.Password.RequireNonAlphanumeric = false;
        o.Lockout.MaxFailedAccessAttempts = 5;
        o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
        o.User.RequireUniqueEmail = true;
    })
    .AddEntityFrameworkStores<AppDbContext>()
    .AddDefaultTokenProviders()
    // Admin › People's "choose a password" link lasts 30 days, the other reset links one (Services/LongLinkTokens.cs)
    .AddTokenProvider<OreBrain.Services.LongLinkTokenProvider>(OreBrain.Services.LongLinkTokenProvider.Name);

// SIGN-IN KEYS: on IIS in App_Data\keys (an app-pool recycle doesn't sign everyone out); on this PC in the project's own Keys\
// folder next to Site\ (never in git, never deployed) – Claude sessions see a private copy of AppData, so AppData isn't safe to share.
var pcKeys = Path.GetFullPath(Path.Combine(builder.Environment.ContentRootPath, "..", "Keys"));
var onIis = Environment.GetEnvironmentVariable("APP_POOL_ID") is not null || Environment.GetEnvironmentVariable("ASPNETCORE_IIS_PHYSICAL_PATH") is not null;
if (!onIis)
{
    Directory.CreateDirectory(pcKeys);
    var keys = Microsoft.AspNetCore.DataProtection.DataProtectionBuilderExtensions.PersistKeysToFileSystem(builder.Services.AddDataProtection(), new DirectoryInfo(pcKeys));
    if (OperatingSystem.IsWindows()) Microsoft.AspNetCore.DataProtection.DataProtectionBuilderExtensions.ProtectKeysWithDpapi(keys);
}
else
{
    try
    {
        var keyDir = Directory.CreateDirectory(Path.Combine(builder.Environment.ContentRootPath, "App_Data", "keys"));
        var keys = Microsoft.AspNetCore.DataProtection.DataProtectionBuilderExtensions.PersistKeysToFileSystem(builder.Services.AddDataProtection(), keyDir);
        if (OperatingSystem.IsWindows()) Microsoft.AspNetCore.DataProtection.DataProtectionBuilderExtensions.ProtectKeysWithDpapi(keys, protectToLocalMachine: true);
    }
    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
}

builder.Services.ConfigureApplicationCookie(o =>
{
    o.LoginPath = "/Account/Login";
    o.AccessDeniedPath = "/Account/AccessDenied";   // a plain "not open to your login" page, not the sign-in form (2026-12-22)
    o.Cookie.Name = "ob.auth";
    o.Cookie.SecurePolicy = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
    o.ExpireTimeSpan = TimeSpan.FromHours(12);
    o.SlidingExpiration = true;
    // A partner whose access has ended (PartnerAccess.ExpiresUtc) is signed out on their next request (cached a minute per user).
    var stampCheck = o.Events.OnValidatePrincipal;
    o.Events.OnValidatePrincipal = async ctx =>
    {
        await stampCheck(ctx);
        var p = ctx.Principal;
        if (p is null || !p.IsInRole(Seeder.DataRoomRole) || p.IsInRole(Seeder.AdminRole)) return;
        if (p.FindFirstValue(ClaimTypes.NameIdentifier) is not { } id) return;
        var cache = ctx.HttpContext.RequestServices.GetRequiredService<IMemoryCache>();
        var expires = await cache.GetOrCreateAsync("partner-expires:" + id, async e =>
        {
            e.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(1);
            var db = ctx.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
            return (await db.Partners.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == id))?.ExpiresUtc;
        });
        if (expires is { } x && x < DateTime.UtcNow)
        {
            ctx.RejectPrincipal();
            await ctx.HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
        }
    };
});
builder.Services.Configure<Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationOptions>(IdentityConstants.TwoFactorRememberMeScheme,
    o => { o.ExpireTimeSpan = TimeSpan.FromDays(30); o.Cookie.Name = "ob.2fa";
           o.Cookie.SecurePolicy = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always; });
builder.Services.AddAntiforgery(o => o.Cookie.SecurePolicy = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always);
builder.Services.Configure<SecurityStampValidatorOptions>(o => o.ValidationInterval = TimeSpan.FromMinutes(5));

// Sign-in levels: Super (Super + Admin), Owner (Admin), Partner (DataRoom), Public.
builder.Services.AddAuthorizationBuilder()
    .AddPolicy("DataRoom", p => p.RequireRole(Seeder.DataRoomRole, Seeder.AdminRole))
    .AddPolicy("Admin", p => p.RequireRole(Seeder.AdminRole))
    .AddPolicy("Super", p => p.RequireRole(Seeder.SuperRole));

builder.Services.AddMemoryCache();
OreBrain.Services.SignInSecurity.AddSignInRateLimit(builder);   // 10 POSTs per 15 min per connection under /Account
builder.Services.AddSingleton<OreBrain.Services.Tours>();       // guided tours (App_Data\tours.json)
builder.Services.AddSingleton<OreBrain.Services.EnquiryMail>(); // notices to Smtp:To
builder.Services.AddHostedService<OreBrain.Services.ClaimSyncService>(); // daily MLAS claims sync (Services/ClaimSync.cs)
// TODO (Modify): the MLAS claims watch (Services/ClaimWatch.cs, parked as _todo/ClaimWatch.cs.txt) is copied but not compiled – it needs the highlight-set claim lists
// to watch instead of kirklandgold.com's own claims. Add AddHostedService<ClaimWatchService>() once it reads them.

// Web Management (our CMS) connection: sign-in pass, the CMS site's header and footer, /embed pages (Services/CmsConnect.cs). Off without Bridge:AppKey.
OreBrain.Services.CmsConnect.Add(builder);

builder.Services.AddRazorPages(o =>
{
    o.Conventions.AuthorizeFolder("/DataRoom", "DataRoom");
    o.Conventions.AuthorizeFolder("/Admin", "Admin");
    o.Conventions.AllowAnonymousToPage("/Admin/Bridge");   // the CMS's signed one-time pass is the proof
    o.Conventions.AddPageRoute("/Demo", "embed/demo");     // the public demo, framed inside a CMS page (_EmbedLayout)
});

builder.Services.AddResponseCompression(o => o.EnableForHttps = true);   // used only for /api/geo (public layers, no secrets in them)
var app = builder.Build();
OreBrain.Services.PartnerTracking.UseProtector(app.Services.GetRequiredService<Microsoft.AspNetCore.DataProtection.IDataProtectionProvider>());
OreBrain.Services.MailSettings.Init(app.Services);   // the mail password: a database setting, Admin › Mail (encrypted)

Directory.CreateDirectory(Path.Combine(app.Environment.ContentRootPath, "App_Data"));
await Seeder.RunAsync(app.Services, app.Environment, cfg);
// one-off heat-map build from the command line, no web server (2026-12-25): dotnet OreBrain.dll --heatmap abitibi [--current]
if (Array.IndexOf(args, "--heatmap") is var hm and >= 0 && hm + 1 < args.Length)
{
    using var hs = app.Services.CreateScope();
    Console.WriteLine(await OreBrain.Services.Prospect.BuildAsync(hs.ServiceProvider.GetRequiredService<OreBrain.Data.AppDbContext>(), args[hm + 1], args.Contains("--current"), m => Console.WriteLine(DateTime.Now.ToString("HH:mm:ss ") + m)));
    return 0;
}
await OreBrain.Services.CmsConnect.EnsureTablesAsync(app.Services);   // bridge_passes / bridge_allowed, only when connected to the CMS
await OreBrain.Services.PersonNames.ScrubAsync(app.Services, app.Logger);   // showings named after a person lose the name (rule: never show people)

// Behind Cloudflare: trust X-Forwarded-Proto only (never -For, which would let anyone dodge the sign-in limits), and only from Cloudflare's own
// addresses (https://www.cloudflare.com/ips, 2026-12-22), so a caller going straight to the server can't claim https. Use Full (strict) with an Origin Certificate.
var forwarded = new Microsoft.AspNetCore.Builder.ForwardedHeadersOptions { ForwardedHeaders = Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedProto };
forwarded.KnownIPNetworks.Clear(); forwarded.KnownProxies.Clear();
foreach (var net in "173.245.48.0/20 103.21.244.0/22 103.22.200.0/22 103.31.4.0/22 141.101.64.0/18 108.162.192.0/18 190.93.240.0/20 188.114.96.0/20 197.234.240.0/22 198.41.128.0/17 162.158.0.0/15 104.16.0.0/13 104.24.0.0/14 172.64.0.0/13 131.0.72.0/22 2400:cb00::/32 2606:4700::/32 2803:f800::/32 2405:b500::/32 2405:8100::/32 2a06:98c0::/29 2c0f:f248::/32".Split(' '))
    forwarded.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(net));
app.UseForwardedHeaders(forwarded);

// No browser login box: IIS adds a Windows login request to any 401, so the site answers 403 instead.
app.Use(async (ctx, next) =>
{
    ctx.Response.OnStarting(() => { if (ctx.Response.StatusCode == StatusCodes.Status401Unauthorized) ctx.Response.StatusCode = StatusCodes.Status403Forbidden; return Task.CompletedTask; });
    await next();
});

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}

// NOINDEX, the whole site (orebrain.ca stays hidden from search engines until Graham says otherwise): robots.txt disallows
// everything, every answer carries X-Robots-Tag, and _Layout / _AdminLayout add <meta name="robots" content="noindex, nofollow">.
app.Use(async (ctx, next) =>
{
    if (ctx.Request.Path.Equals("/robots.txt", StringComparison.OrdinalIgnoreCase))
    {
        ctx.Response.ContentType = "text/plain";
        ctx.Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
        await ctx.Response.WriteAsync("User-agent: *\nDisallow: /\n");
        return;
    }
    ctx.Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
    await next();
});

// Security headers on every answer: only our own pages may frame ours, except /embed pages inside the CMS site (Embed:FrameAncestors).
app.Use(async (ctx, next) =>
{
    var h = ctx.Response.Headers;
    h.XContentTypeOptions = "nosniff";
    var frames = OreBrain.Services.CmsConnect.FrameAncestors(ctx, cfg);
    if (frames == "'self'") h.XFrameOptions = "SAMEORIGIN";
    h.ContentSecurityPolicy = $"frame-ancestors {frames}; object-src 'none'; base-uri 'self'";
    h["Content-Security-Policy-Report-Only"] = "script-src 'self' 'unsafe-inline' https://cdnjs.cloudflare.com https://cdn.jsdelivr.net; script-src-attr 'none'; object-src 'none'; base-uri 'self'";
    h["Referrer-Policy"] = "strict-origin-when-cross-origin";
    h["Permissions-Policy"] = "camera=(), microphone=(), payment=(), usb=()";
    await next();
});
// a browser asking for a missing page gets the "Page not found" page (still 404); APIs keep plain 404s
app.UseWhen(ctx => HttpMethods.IsGet(ctx.Request.Method) && ctx.Request.Headers.Accept.ToString().Contains("text/html")
                   && !ctx.Request.Path.StartsWithSegments("/api"),
           b => b.UseStatusCodePages(async sc =>
           {
               if (sc.HttpContext.Response.StatusCode != 404) return;
               var ctx = sc.HttpContext;
               var original = ctx.Request.Path;
               ctx.Request.Path = "/not-found";
               ctx.SetEndpoint(null);
               ctx.Request.RouteValues.Clear();
               try { await sc.Next(ctx); } finally { ctx.Request.Path = original; }
           }));
app.UseHttpsRedirection();
app.UseWhen(c => c.Request.Path.StartsWithSegments("/api/geo"), a => a.UseResponseCompression());
app.UseStaticFiles();
app.Use(OreBrain.Services.ClientSites.Middleware);   // a client's own domain: "/" shows its set's profile page (Admin › Client sites)
app.Use(OreBrain.Services.CmsConnect.MovedPages);    // with Cms:SiteUrl: "/terms", "/contact" live on the CMS site, "/" = the map
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
if (app.Environment.IsDevelopment()) OreBrain.Services.DevOwner.UseDevOwner(app, devOwner);   // localhost = Super admin, no password (DevAutoLogin)
OreBrain.Services.SignInSecurity.UseOwnerTwoStep(app);      // owners: two-step before Owner pages when Security:RequireOwnerTwoStep
app.UseAuthorization();
OreBrain.Services.PropertyFacts.UseUnverified(app);     // logins in Data:Unverified see unchecked AI readings, labelled (going-live plan, 2026-12-25)
app.Use(OreBrain.Services.ClientSites.ThreeDGate);      // 3D add-on: /map/3d and its data only for sets with 3D on (Admin › Client sites)
app.Use(OreBrain.Services.PartnerTracking.Middleware);   // signed-in partners' visits (one row per visit)
app.Use(OreBrain.Services.LastUsed.Middleware);          // every login's "last used" for Admin › People

app.MapRazorPages();
app.MapGet("/Admin/Users", (HttpContext h) => Results.Redirect("/Admin/People" + h.Request.QueryString));
app.MapGet("/admin/login", () => Results.Redirect("/Account/Login?ReturnUrl=%2Fadmin"));
OreBrain.Services.SiteSettings.MapSiteSettings(app);     // /api/site-settings (Admin › Site settings)
OreBrain.Services.SavedViews.MapSavedViews(app);         // /api/saved-views
OreBrain.Services.PartnerTracking.Map(app);              // /t/o, /t/c (email opens and clicks), POST /api/track (kg-track.js)
OreBrain.Services.UserRequests.MapUserRequests(app);     // POST /api/requests: the "? Ask" panel
OreBrain.Services.HighlightSets.Map(app);                // POST /set/switch, GET /set-docs/{id} (walled off per set)
OreBrain.Services.ClientSites.Map(app);                  // /m/{set} short link, /properties/{set}/{property}/3d (profile pages: Pages/Properties)
OreBrain.Services.ReportPdfs.Map(app);                   // /api/report-pdfs/{file}: where the province's report PDFs are, for the pop-up viewer
OreBrain.Services.PublicGeo.Map(app);                    // /api/geo/{bedrock|faults|mdi}, /api/geo/sources (public OGS layers for /map)
OreBrain.Services.ShowingCard.Map(app);                  // /api/geo/mdi/{id}: the bigger card for one mine or showing (/map and /map/3d)
OreBrain.Services.Terrain.Map(app);                      // /api/3d/*: the real ground, photo and drill holes round a property (/map/3d)
OreBrain.Services.Holders.Map(app);                      // /api/geo/holders: who holds what, all Ontario, one block per holder
OreBrain.Services.PropertyPacks.Map(app);                // /api/pack/{slug}: one property's pack for the 3D view (property packs, 2026-12-23)
OreBrain.Services.OntarioSurveys.Map(app);              // /api/surveys: surveys found in filed reports, Ontario layer (Surveys menu on /map; 2026-12-24)
OreBrain.Services.SetData.Map(app);                     // /api/setdata/{id}: a set's own grid lines etc., only for that set's logins (import plan stage A, 2026-12-23)
OreBrain.Services.OpenGround.Map(app);                   // /api/claims/open: grid cells MLAS marks Available in a camp-sized view (the claims layer on /map)
OreBrain.Services.Prospect.Map(app);                     // /api/geo/prospect (first-draft heat map: meta, png, click)
OreBrain.Services.PropertyFacts.Map(app);                // /api/facts/property (what was read from the reports on a property, with pages)
OreBrain.Services.GoldTestLayer.Map(app);                // /api/gold/test (/map layer "Gold results (test data)": AI-read gold, IsTest, Development only)
OreBrain.Services.Deals.Map(app);                        // /api/deals (first-draft deal list for the set that is on)
OreBrain.Services.Targets.Map(app);                      // /api/targets (strong geology, no recorded drilling: blocks ranked for the set that is on)
OreBrain.Services.AskBrain.Map(app);                     // /api/ask (Ask the Brain: typed question -> sourced rows; plain rules, no AI)
OreBrain.Services.FindPlace.Map(app);                    // /api/find (the /map search box: townships and mine / showing names)
OreBrain.Services.RankProperty.Map(app);                 // /api/rank (Rank my property: claim numbers or a lat/long -> evaluation report from our tables; /map/rank)
OreBrain.Services.RankGrades.Map(app);                   // /api/geo/rankgrades (graded records for the Rank grades layer on /map, ob-rank-link.js)
OreBrain.Services.ScoreWhy.Map(app);                     // /api/rank/why (why a graded record scores what it does, line by line, with sources) + /api/rank/coverage (how much of each score is measured)
OreBrain.Services.ShortList.Map(app);                    // /api/shortlist (/map layer "Short-listed areas": our two area short lists, Admins only)
OreBrain.Services.CmsConnect.Map(app);                 // /health, and with the CMS: /connected/ping, /connected/summary
// HEALTH CHECK: "ok" when the site is up and reaches its database, else 503.
app.MapGet("/healthz", async (AppDbContext db, HttpContext http) =>
{
    http.Response.Headers.CacheControl = "no-store";
    return await db.Database.CanConnectAsync(http.RequestAborted)
        ? Results.Text("ok") : Results.Text("database unreachable", statusCode: StatusCodes.Status503ServiceUnavailable);
});

app.Run();
return 0;
