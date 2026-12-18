using System.Net;
using System.Text;

namespace OreBrain.Services;

/// <summary>One label/value line in an email: the value is plain text (encoded here); with <see cref="Url"/> it is a link.
/// A null or blank value shows "–".</summary>
public readonly record struct EmailRow(string Label, string? Value, string? Url = null);

/// <summary>Open and click tracking for an email to a partner (Services/PartnerTracking.cs): the 1×1 picture's address, and a
/// function that turns a button's address into a counted one.</summary>
public sealed record EmailTrack(string Pixel, Func<string, string> Link);

/// <summary>One attachment row: name, size ("1.2 MB") and kind ("PDF, 4 pages"); size and kind may be left out. With
/// <see cref="Bytes"/> on every row, the table ends with a total.</summary>
public readonly record struct EmailFile(string Name, string? Size = null, string? Kind = null, long? Bytes = null);

/// <summary>
/// The one look every site email uses (owner's pick 2026-10-23, "design A – Navy &amp; gold"): a navy header band with the logo,
/// a gold rule, a white card (kicker, title, then blocks in order), a footer saying why the reader got it. Builds the HTML and a
/// matching plain-text part together, so the two never drift. HTML is Outlook-desktop safe: tables, inline styles, system fonts,
/// a VML button for Outlook and a padded link for everyone else. The logo is an inline (cid:) image that
/// <see cref="EnquiryMail"/> attaches from wwwroot/assets/email, so it shows even before the site is live.
/// Usage: <c>new EmailLayout("New question · from the Explore page", subject) { Badge = "Request #6", Why = "…" }
/// .Quote(body).Rows(...).Button(url, "Open request #6").Build()</c>.
/// </summary>
public sealed class EmailLayout(string kicker, string title)
{
    public const string LogoCid = "ob-logo";
    public const string LogoFile = "assets/email/ob-logo-email.png";   // TODO: no Ore Brain logo yet – the alt text shows until one is added   // under wwwroot; 360×104, shown at 170×49

    const string Navy = "#1f2d3a", Gold = "#fac11c", GoldText = "#8a6400", Ink = "#1f2933", Muted = "#5d6b78", Line = "#e3e8ed",
                 Page = "#e9edf1", Font = "'Segoe UI',Roboto,Helvetica,Arial,sans-serif";

    /// <summary>Small gold text at the right of the header band, e.g. "Request #6".</summary>
    public string? Badge { get; init; }
    /// <summary>The grey line mail apps show after the subject in the inbox list; the first block's text when not set.</summary>
    public string? Preheader { get; init; }
    /// <summary>Footer: why the reader got this email.</summary>
    public string Why { get; init; } = "You got this email from the orebrain.ca website.";
    /// <summary>Count opens and button clicks (emails to partners and applicants only – never the owners' own notices).</summary>
    public EmailTrack? Track { get; init; }

    readonly StringBuilder h = new(), t = new();
    string? firstText;

    static string E(string? s) => WebUtility.HtmlEncode(s ?? "");
    static string Br(string? s) => E(s).Replace("\r\n", "\n").Replace("\n", "<br>");
    static string Blank(string? s) => string.IsNullOrWhiteSpace(s) ? "–" : s.Trim();

    EmailLayout Block(string html, int gap = 18)
    {
        h.Append($"""<tr><td class="kg-card kg-p" bgcolor="#ffffff" style="background:#ffffff;padding:0 32px {gap}px">{html}</td></tr>""");
        return this;
    }

    /// <summary>A plain paragraph (line breaks kept).</summary>
    public EmailLayout Text(string s)
    {
        firstText ??= s;
        t.AppendLine(s).AppendLine();
        return Block($"""<div class="kg-ink" style="font-family:{Font};font-size:15px;line-height:1.6;color:{Ink}">{Br(s)}</div>""");
    }

    /// <summary>The sender's own words: a pale box with a gold bar on the left.</summary>
    public EmailLayout Quote(string? s)
    {
        s = string.IsNullOrWhiteSpace(s) ? "(no message)" : s.Trim();
        firstText ??= s;
        t.AppendLine(string.Join("\n", s.Replace("\r\n", "\n").Split('\n').Select(l => "  " + l))).AppendLine();
        return Block($"""
            <table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0"><tr>
            <td class="kg-quote kg-ink" bgcolor="#f6f8fa" style="border-left:4px solid {Gold};background:#f6f8fa;padding:14px 18px;font-family:{Font};font-size:15px;line-height:1.55;color:{Ink}">{Br(s)}</td></tr></table>
            """);
    }

    /// <summary>The owners' formatted reply to a request (<see cref="ReplyFormat"/>: headings, bullets, tables, an answer box).</summary>
    public EmailLayout Rich(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return this;
        firstText ??= ReplyFormat.FirstLine(s);
        t.AppendLine(ReplyFormat.Text(s)).AppendLine();
        return Block(ReplyFormat.Html(s), 6);
    }

    /// <summary>An attention band (a reminder, a warning): gold-tinted, bold.</summary>
    public EmailLayout Notice(string s)
    {
        firstText ??= s;
        t.AppendLine(s.ToUpperInvariant()).AppendLine();
        return Block($"""
            <table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0"><tr>
            <td bgcolor="#fff4d6" style="background:#fff4d6;border:1px solid #f1d58a;border-radius:6px;padding:10px 14px;font-family:{Font};font-size:14px;font-weight:700;line-height:1.45;color:#5c4300">{Br(s)}</td></tr></table>
            """);
    }

    /// <summary>A small grey heading above the next block (e.g. "The offer").</summary>
    public EmailLayout Heading(string s)
    {
        t.AppendLine(s.ToUpperInvariant());
        return Block($"""<div style="font-family:{Font};font-size:12px;font-weight:700;letter-spacing:.06em;text-transform:uppercase;color:{Muted}">{E(s)}</div>""", 6);
    }

    /// <summary>Tight label/value rows with hairlines between them.</summary>
    public EmailLayout Rows(params EmailRow[] rows) => Rows((IEnumerable<EmailRow>)rows);

    public EmailLayout Rows(IEnumerable<EmailRow> rows)
    {
        var sb = new StringBuilder("""<table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0">""");
        var first = true;
        foreach (var r in rows)
        {
            var v = Blank(r.Value);
            var top = first ? "" : $"border-top:1px solid {Line};";
            var val = r.Url is null || v == "–" ? Br(v)
                : $"""<a href="{E(r.Url)}" style="color:{GoldText};text-decoration:underline">{E(v)}</a>""";
            sb.Append($"""
                <tr><td style="{top}padding:8px 14px 8px 0;font-family:{Font};font-size:12px;font-weight:600;letter-spacing:.04em;text-transform:uppercase;color:{Muted};white-space:nowrap;vertical-align:top;width:110px">{E(r.Label)}</td>
                <td class="kg-ink" style="{top}padding:8px 0;font-family:{Font};font-size:14px;line-height:1.45;color:{Ink};vertical-align:top">{val}</td></tr>
                """);
            t.AppendLine($"{r.Label}: {v}");
            if (r.Url is not null && v != "–" && !r.Url.StartsWith("mailto:") && r.Url != v) t.AppendLine($"  <{r.Url}>");
            first = false;
        }
        t.AppendLine();
        return Block(sb.Append("</table>").ToString());
    }

    /// <summary>One line per row: the label in bold, then " · " and the value (left out when blank) (linked when <see cref="EmailRow.Url"/> is set),
    /// hairlines between lines – for lists of people (owner 2026-11-21: "One line per email").</summary>
    public EmailLayout Lines(IEnumerable<EmailRow> rows)
    {
        var sb = new StringBuilder("""<table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0">""");
        var first = true;
        foreach (var r in rows)
        {
            var v = Blank(r.Value);
            var top = first ? "" : $"border-top:1px solid {Line};";
            var val = r.Url is null || v == "–" ? E(v)
                : $"""<a href="{E(r.Url)}" style="color:{GoldText};text-decoration:underline">{E(v)}</a>""";
            sb.Append($"""<tr><td class="kg-ink" style="{top}padding:5px 0;font-family:{Font};font-size:14px;line-height:1.4;color:{Ink}"><b>{E(r.Label)}</b>{(v == "–" ? "" : $" <span style=\"color:{Muted}\">·</span> {val}")}</td></tr>""");
            t.AppendLine(v == "–" ? $"  {r.Label}" : $"  {r.Label} · {v}");
            if (r.Url is not null && v != "–" && !r.Url.StartsWith("mailto:") && r.Url != v) t.AppendLine($"    <{r.Url}>");
            first = false;
        }
        t.AppendLine();
        return Block(sb.Append("</table>").ToString());
    }

    /// <summary>A picture carried in the email itself – an inline cid: image that the caller attaches (EnquiryMail.SendTextAsync's
    /// pictures) – full width, a small heading over it and a caption under it; the picture is a link when <paramref name="url"/> is
    /// given. Used for the page screenshot of a "? Ask" request (owner 2026-12-06).</summary>
    public EmailLayout Picture(string cid, string heading, string? caption = null, string? url = null)
    {
        var img = $"""<img src="cid:{E(cid)}" width="536" alt="{E(heading)}" style="display:block;width:100%;max-width:536px;height:auto;border:1px solid {Line};border-radius:6px">""";
        if (url is not null) img = $"""<a href="{E(url)}" style="text-decoration:none">{img}</a>""";
        t.AppendLine($"{heading.ToUpperInvariant()}: in the HTML version of this email" + (url is null ? "" : $" and at <{url}>")).AppendLine();
        return Block($"""<div style="font-family:{Font};font-size:12px;font-weight:600;letter-spacing:.04em;text-transform:uppercase;color:{Muted};padding-bottom:8px">{E(heading)}</div>{img}""" +
            (caption is null ? "" : $"""<div style="font-family:{Font};font-size:12px;line-height:1.4;color:{Muted};padding-top:6px">{E(caption)}</div>"""));
    }

    /// <summary>The attachments: one full-width table, a row per file – the navy type tag (PDF, XLSX, JPG …), the name with
    /// its kind under it ("PDF, 4 pages", "Excel workbook", "Picture 1600 × 900"), and the size on the right.</summary>
    public EmailLayout Files(IEnumerable<string> names, string heading = "Attachments") => Files(names.Select(n => new EmailFile(n)), heading);

    public EmailLayout Files(IEnumerable<EmailFile> files, string heading = "Attachments")
    {
        var list = files.Where(f => !string.IsNullOrWhiteSpace(f.Name)).ToList();
        if (list.Count == 0) return this;
        t.AppendLine($"{heading.ToUpperInvariant()} ({list.Count})");
        var sb = new StringBuilder($"""<div style="font-family:{Font};font-size:12px;font-weight:600;letter-spacing:.04em;text-transform:uppercase;color:{Muted};padding-bottom:8px">{E(heading)} ({list.Count})</div>""");
        sb.Append($"""<table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0" style="border:1px solid {Line};border-radius:8px;border-collapse:separate">""");
        for (var i = 0; i < list.Count; i++)
        {
            var f = list[i];
            var ext = Path.GetExtension(f.Name).TrimStart('.').ToUpperInvariant();
            if (ext.Length is 0 or > 4) ext = "FILE";
            var kind = string.IsNullOrWhiteSpace(f.Kind) ? KindOf(ext) : f.Kind.Trim();
            var top = i == 0 ? "" : $"border-top:1px solid {Line};";
            sb.Append($"""
                <tr><td width="52" style="{top}padding:10px 0 10px 12px;vertical-align:middle;width:52px">
                <table role="presentation" cellpadding="0" cellspacing="0" border="0"><tr><td bgcolor="{Navy}" align="center" style="background:{Navy};border-radius:4px;width:40px;padding:5px 0;font-family:{Font};font-size:10px;font-weight:700;letter-spacing:.06em;color:{Gold}">{ext}</td></tr></table></td>
                <td class="kg-ink" style="{top}padding:10px 10px 10px 4px;vertical-align:middle;font-family:{Font};font-size:14px;line-height:1.35;color:{Ink};word-break:break-word">{E(f.Name)}<br><span style="font-size:12px;color:{Muted}">{E(kind)}</span></td>
                <td align="right" style="{top}padding:10px 14px 10px 0;vertical-align:middle;font-family:{Font};font-size:13px;color:{Muted};white-space:nowrap">{E(f.Size ?? "")}</td></tr>
                """);
            t.AppendLine($"  - {f.Name}" + (f.Size is null ? "" : $" · {f.Size}") + $" · {kind}");
        }
        if (list.Count > 1 && list.All(f => f.Bytes is not null))
        {
            var total = $"{list.Count} files · {SizeText(list.Sum(f => f.Bytes!.Value))}";
            sb.Append($"""
                <tr><td colspan="3" align="right" bgcolor="#f6f8fa" class="kg-quote" style="border-top:1px solid {Line};background:#f6f8fa;padding:8px 14px;font-family:{Font};font-size:12px;font-weight:600;color:{Muted};border-radius:0 0 8px 8px">Total: {E(total)}</td></tr>
                """);
            t.AppendLine($"  Total: {total}");
        }
        t.AppendLine();
        return Block(sb.Append("</table>").ToString());
    }

    /// <summary>The kind line when the caller has nothing better: from the file type.</summary>
    static string KindOf(string ext) => ext switch
    {
        "PDF" => "PDF document",
        "XLSX" or "XLS" or "XLSM" => "Excel workbook",
        "CSV" => "CSV table",
        "DOCX" or "DOC" => "Word document",
        "PPTX" or "PPT" => "PowerPoint deck",
        "JPG" or "JPEG" or "PNG" or "GIF" or "WEBP" or "HEIC" or "TIF" or "TIFF" or "BMP" => "Picture",
        "TXT" => "Text file",
        "ZIP" => "Zip archive",
        "KMZ" or "KML" => "Google Earth file",
        "DXF" or "DWG" => "CAD drawing",
        _ => ext == "FILE" ? "File" : ext + " file",
    };

    /// <summary>"240 KB", "1.2 MB" – the same wording as the request pages.</summary>
    public static string SizeText(long b) => b < 1024 * 1024 ? $"{Math.Max(1, b / 1024)} KB" : $"{b / 1048576.0:0.0} MB";

    /// <summary>A file on disk as an attachment row: its size when it exists, and the caller's kind text if any.</summary>
    public static EmailFile FileAt(string? path, string shownName, string? kind = null)
    {
        long? bytes = path is not null && File.Exists(path) ? new FileInfo(path).Length : null;
        return new(shownName, bytes is { } b ? SizeText(b) : null, kind, bytes);
    }

    /// <summary>The main action: a gold button (VML for Outlook desktop), with an optional small note under it.</summary>
    public EmailLayout Button(string url, string label, string? note = null)
    {
        var href = Track?.Link(url) ?? url;   // the plain text keeps the real address
        t.AppendLine($"{label}:").AppendLine($"<{url}>");
        if (note is not null) t.AppendLine(note);
        t.AppendLine();
        var w = Math.Clamp(label.Length * 9 + 60, 180, 420);
        var html = $"""
            <table role="presentation" cellpadding="0" cellspacing="0" border="0"><tr><td>
            <!--[if mso]><v:roundrect xmlns:v="urn:schemas-microsoft-com:vml" xmlns:w="urn:schemas-microsoft-com:office:word" href="{E(href)}" style="height:46px;v-text-anchor:middle;width:{w}px;" arcsize="12%" stroke="f" fillcolor="{Gold}"><w:anchorlock/><center style="color:{Navy};font-family:Segoe UI,Arial,sans-serif;font-size:15px;font-weight:bold;">{E(label)} &#8594;</center></v:roundrect><![endif]-->
            <!--[if !mso]><!-- --><a href="{E(href)}" style="display:inline-block;background:{Gold};color:{Navy};font-family:{Font};font-size:15px;font-weight:700;line-height:46px;padding:0 26px;border-radius:6px;text-decoration:none">{E(label)} &#8594;</a><!--<![endif]-->
            </td></tr></table>
            """;
        if (note is not null)
            html += $"""<div style="font-family:{Font};font-size:12px;line-height:1.5;color:{Muted};padding-top:10px">{Br(note)}</div>""";
        return Block(html, 22);
    }

    /// <summary>The finished email: (plain text, HTML).</summary>
    public (string Text, string Html) Build()
    {
        var text = new StringBuilder();
        text.AppendLine($"ORE BRAIN{(Badge is null ? "" : " · " + Badge.ToUpperInvariant())}");
        text.AppendLine(kicker).AppendLine();
        text.AppendLine(title).AppendLine(new string('=', Math.Min(title.Length, 60))).AppendLine();
        text.Append(t);
        text.AppendLine("--").AppendLine("Ore Brain · https://orebrain.ca").AppendLine(Why);

        var pre = Preheader ?? firstText ?? title;
        if (pre.Length > 140) pre = pre[..140] + "…";
        var pixel = Track is null ? "&nbsp;"
            : $"""<img src="{E(Track.Pixel)}" width="1" height="1" alt="" style="display:block;width:1px;height:1px;border:0">""";
        var badge = Badge is null ? "" : $"""<td align="right" style="vertical-align:middle;font-family:{Font};font-size:12px;font-weight:700;letter-spacing:.08em;text-transform:uppercase;color:{Gold}">{E(Badge)}</td>""";
        var html = $$"""
            <!doctype html><html lang="en" xmlns="http://www.w3.org/1999/xhtml" xmlns:v="urn:schemas-microsoft-com:vml" xmlns:o="urn:schemas-microsoft-com:office:office"><head>
            <meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><meta name="x-apple-disable-message-reformatting">
            <meta name="color-scheme" content="light dark"><meta name="supported-color-schemes" content="light dark"><title>{{E(title)}}</title>
            <!--[if mso]><noscript><xml><o:OfficeDocumentSettings><o:PixelsPerInch>96</o:PixelsPerInch></o:OfficeDocumentSettings></xml></noscript><![endif]-->
            <style>
            @media (max-width:620px){.kg-w{width:100%!important}.kg-p{padding-left:20px!important;padding-right:20px!important} }
            @media (prefers-color-scheme:dark){.kg-page{background:#121a22!important}.kg-card{background:#1b2631!important}.kg-quote{background:#24313e!important}
            .kg-ink{color:#e8edf2!important}.kg-title{color:#ffffff!important}.kg-foot{color:#90a3b5!important} }
            </style></head>
            <body class="kg-page" style="margin:0;padding:0;background:{{Page}};-webkit-text-size-adjust:100%">
            <div style="display:none;max-height:0;overflow:hidden;mso-hide:all">{{E(pre)}}&#847;&zwnj;&nbsp;&#847;&zwnj;&nbsp;&#847;&zwnj;&nbsp;&#847;&zwnj;&nbsp;</div>
            <table role="presentation" class="kg-page" width="100%" cellpadding="0" cellspacing="0" border="0" bgcolor="{{Page}}" style="background:{{Page}}"><tr><td align="center" style="padding:24px 12px">
            <!--[if mso]><table role="presentation" width="600" cellpadding="0" cellspacing="0" border="0"><tr><td><![endif]-->
            <table role="presentation" class="kg-w" width="600" cellpadding="0" cellspacing="0" border="0" style="width:600px;max-width:600px">
            <tr><td bgcolor="{{Navy}}" class="kg-p" style="background:{{Navy}};padding:22px 32px;border-radius:10px 10px 0 0">
            <table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0"><tr>
            <td style="vertical-align:middle"><a href="https://orebrain.ca" style="text-decoration:none"><img src="cid:{{LogoCid}}" width="170" height="49" alt="ORE BRAIN" style="display:block;border:0;font-family:{{Font}};font-size:20px;font-weight:700;color:{{Gold}}"></a></td>
            {{badge}}</tr></table></td></tr>
            <tr><td bgcolor="{{Gold}}" style="background:{{Gold}};height:4px;line-height:4px;font-size:0">&nbsp;</td></tr>
            <tr><td class="kg-card kg-p" bgcolor="#ffffff" style="background:#ffffff;padding:28px 32px 18px">
            <div style="font-family:{{Font}};font-size:12px;font-weight:700;letter-spacing:.08em;text-transform:uppercase;color:#b8860b">{{E(kicker)}}</div>
            <h1 class="kg-title" style="margin:6px 0 0;font-family:{{Font}};font-size:23px;line-height:1.3;font-weight:700;color:{{Navy}}">{{E(title)}}</h1></td></tr>
            {{h}}
            <tr><td class="kg-card" bgcolor="#ffffff" style="background:#ffffff;height:12px;line-height:12px;font-size:0;border-radius:0 0 10px 10px">{{pixel}}</td></tr>
            <tr><td class="kg-p kg-foot" style="padding:22px 32px 8px;font-family:{{Font}};font-size:12px;line-height:1.6;color:{{Muted}};text-align:center">
            <b>Ore Brain</b> · <a href="https://orebrain.ca" style="color:{{GoldText}};text-decoration:none">orebrain.ca</a><br>{{E(Why)}}</td></tr>
            </table>
            <!--[if mso]></td></tr></table><![endif]-->
            </td></tr></table></body></html>
            """;
        return (text.ToString(), html);
    }
}
