using System.Collections.Concurrent;
using System.Net;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Caching.Memory;

namespace OreBrain.Services;

/// <summary>
/// The province's assessment-report PDFs for the pop-up viewer (wwwroot/assets/kg-pdfview.js), 2026-12-18. Nothing is stored here:
///  * GET /api/report-pdfs/{file} – one report's PDFs (title, pages, address), read from its public GeologyOntario record page when
///    someone first opens it, then kept in memory for 12 hours. 404 = no record or no PDF; 502 = the province's site didn't answer.
/// The PDFs themselves are never passed through our server (2026-12-20, Graham: saves our bandwidth and shows the province's own copy):
/// the viewer frames them straight from the province's file host at the cited page. The old /api/pdf pass-through was removed.
/// Needs a sign-in (DataRoom), like the rest of the map.
/// </summary>
public static partial class ReportPdfs
{
    const string Base = "https://prd-0420-geoontario-0000-blob-cge0eud7azhvfsf7.z01.azurefd.net/lrc-geology-documents/assessment/";
    const string Record = "https://www.geologyontario.mndm.gov.on.ca/mndmfiles/afri/data/records/";
    // recent filings (2022+) have no page on the old site, only on the new one, and their files are named {file}/{file}_01.pdf, _02 ... (2026-12-22)
    const string NewRecord = "https://www.geologyontario.mines.gov.on.ca/assessment/";
    public sealed record Pdf(string Title, int? Pages, string Url);

    static readonly HttpClient Http = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(10), AllowAutoRedirect = false })
        { Timeout = TimeSpan.FromMinutes(10) };
    // the file host answers 429 when asked for many pieces at once: at most 4 requests at a time, "too many" is retried
    static readonly SemaphoreSlim Upstream = new(4, 4);
    static readonly ConcurrentDictionary<string, Lazy<Task<Pdf[]>>> Loading = new();   // two clicks on one report = one look-up

    [GeneratedRegex(@"^(2\d{10}|\d{2}[A-P]\d{2}[NS][EW]\d{4})$")] private static partial Regex FileId();
    // a row of the record page that links a PDF: its address, its title, and the cells after it (Reports table: size in KB, pages)
    [GeneratedRegex(@"<a[^>]+href=""[^""]*/mndmfiles/afri/data/imaging/(?<dir>[^""/]+)/(?<name>[^""/]+)\.pdf""[^>]*>(?<title>.*?)</a>\s*</div>(?:\s*<div class=""rTableCell"">\s*[\d,]*\s*</div>\s*<div class=""rTableCell"">\s*(?<pages>\d[\d,]*)\s*</div>)?",
        RegexOptions.IgnoreCase | RegexOptions.Singleline)] private static partial Regex PdfRow();

    public static void Map(WebApplication app)
    {
        app.MapGet("/api/report-pdfs/{file}", async (string file, IMemoryCache cache, HttpContext http, ILoggerFactory lf) =>
        {
            file = file.ToUpperInvariant();
            if (!FileId().IsMatch(file)) return Results.NotFound();
            http.Response.Headers.CacheControl = "private, no-store";
            if (!cache.TryGetValue("report-pdfs:" + file, out Pdf[]? list))
            {
                try { list = await Loading.GetOrAdd(file, f => new(() => LookUp(f))).Value; }
                catch (Exception e) when (e is HttpRequestException or OperationCanceledException)
                {
                    lf.CreateLogger("ReportPdfs").LogWarning("Report {File}: {Error}", file, e.Message);
                    return Results.StatusCode(StatusCodes.Status502BadGateway);   // not kept: the next click asks again
                }
                finally { Loading.TryRemove(file, out _); }
                cache.Set("report-pdfs:" + file, list, TimeSpan.FromHours(list.Length > 0 ? 12 : 1));
            }
            return list!.Length == 0 ? Results.NotFound() : Results.Json(new { file, record = list.Any(p => p.Url.Contains("/" + file + "_")) ? NewRecord + file : Record + file + ".html", pdfs = list });
        }).RequireAuthorization("DataRoom");
    }

    static async Task<Pdf[]> LookUp(string file)
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        using var page = await Http.GetAsync(Record + file + ".html", stop.Token);
        if (page.StatusCode == HttpStatusCode.NotFound) return await Numbered(file, stop.Token);
        page.EnsureSuccessStatusCode();
        var html = await page.Content.ReadAsStringAsync(stop.Token);
        var rows = PdfRow().Matches(html).DistinctBy(m => m.Groups["dir"].Value + "/" + m.Groups["name"].Value);
        var found = await Task.WhenAll(rows.Select(async m =>
        {
            var url = await Address(Part(m, "dir") + "/" + Part(m, "name"), stop.Token);
            return url is null ? null : new Pdf(Text(m.Groups["title"].Value),
                int.TryParse(m.Groups["pages"].Value.Replace(",", ""), out var n) ? n : null, url);
        }));
        return found.OfType<Pdf>().ToArray();

        static string Part(Match m, string g) => Uri.EscapeDataString(Uri.UnescapeDataString(WebUtility.HtmlDecode(m.Groups[g].Value)));
    }

    // no old record page: ask the file host for {file}_01.pdf, _02 ... until one is missing (titles and page counts are only on the new site)
    static async Task<Pdf[]> Numbered(string file, CancellationToken ct)
    {
        var list = new List<Pdf>();
        for (var n = 1; n <= 9; n++)
        {
            var url = await Address(file + "/" + file + "_" + n.ToString("00"), ct);
            if (url is null) break;
            list.Add(new Pdf(n == 1 ? "Report" : "Report, part " + n, null, url));
        }
        return list.ToArray();
    }

    // the file host's names are case-sensitive and the ending varies (.Pdf mostly; .pdf for the numbered files): ask for the first bytes of each spelling
    static async Task<string?> Address(string path, CancellationToken ct)
    {
        await Upstream.WaitAsync(ct);
        try
        {
            foreach (var ext in new[] { ".Pdf", ".pdf", ".PDF" })
            {
                using var r = await Ask(new Uri(Base + path + ext), "bytes=0-4", ct);
                if (r.IsSuccessStatusCode) return Base + path + ext;
                if (r.StatusCode != HttpStatusCode.NotFound) r.EnsureSuccessStatusCode();
            }
            return null;
        }
        finally { Upstream.Release(); }
    }

    static async Task<HttpResponseMessage> Ask(Uri uri, string range, CancellationToken ct)
    {
        for (var tryNo = 0; ; tryNo++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, uri);
            if (range.Length > 0) req.Headers.TryAddWithoutValidation("Range", range);
            var res = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            if (res.StatusCode is not (HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable) || tryNo == 3) return res;
            var wait = res.Headers.RetryAfter?.Delta ?? TimeSpan.FromMilliseconds(500 * (1 << tryNo));
            res.Dispose();
            await Task.Delay(wait > TimeSpan.FromSeconds(4) ? TimeSpan.FromSeconds(4) : wait, ct);
        }
    }

    static string Text(string html) => Regex.Replace(WebUtility.HtmlDecode(Regex.Replace(html, "<[^>]+>", " ")), @"\s+", " ").Trim();
}
