using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace OreBrain.Services;

/// <summary>
/// The owners' reply to a request (Admin › Requests), with a little formatting so an answer can read like a proper letter –
/// headings, a table, an answer box (owner 2026-10-25: "respond to requests via the website that look like this"). Lines that
/// start with:
///   "## "  a section heading          "- "  a bullet          "> "  a highlighted answer box
///   "|"    a table row – the first row is the header, a "|---|" row is skipped, a row whose first cell is **bold** is tinted
/// and **bold** anywhere; web addresses become links. Everything else is plain paragraphs. The text is HTML-encoded first, so
/// nothing typed becomes a tag. One HTML (tables and inline styles only, Outlook-safe) goes in the email
/// (<see cref="EmailLayout.Rich"/>), on My requests and in the Admin preview; <see cref="Text"/> is the email's plain part.
/// A reply with none of these marks keeps its old look (the quote box).
/// </summary>
public static class ReplyFormat
{
    const string Navy = "#1f2d3a", Gold = "#fac11c", Ink = "#1f2933", Muted = "#5d6b78", Line = "#e3e8ed",
                 Font = "'Segoe UI',Roboto,Helvetica,Arial,sans-serif";

    /// <summary>The reply box's limit (the column is nvarchar(max) since migration ReplyToUserMax).</summary>
    public const int MaxLength = 10000;

    static readonly Regex Bold = new(@"\*\*(.+?)\*\*"), Url = new(@"https?://[^\s<""]*[^\s<"".,;:!?)]"),
                          Rule = new(@"^:?-{2,}:?$"), Number = new(@"^[\d\s.,°+\-–()%$]+$");

    /// <summary>True when the reply uses any of the marks (else it is shown as before, in the quote box).</summary>
    public static bool HasFormatting(string? s) => !string.IsNullOrWhiteSpace(s) &&
        (Bold.IsMatch(s) || s.Replace("\r\n", "\n").Split('\n').Select(l => l.TrimStart()).Any(l => Kind(l) is 'h' or 'l' or 'q' or 't'));

    static char Kind(string t) => t.Length == 0 ? ' ' : t.StartsWith("## ") || t.StartsWith("# ") ? 'h'
        : t.StartsWith("- ") || t.StartsWith("* ") ? 'l' : t.StartsWith('>') ? 'q' : t.StartsWith('|') ? 't' : 'p';

    /// <summary>The reply cut into blocks: runs of lines of one kind (each heading on its own).</summary>
    static List<(char K, List<string> L)> Blocks(string s)
    {
        var all = new List<(char K, List<string> L)>();
        (char K, List<string> L) cur = (' ', new());
        foreach (var raw in s.Replace("\r\n", "\n").Split('\n'))
        {
            var t = raw.Trim();
            var k = Kind(t);
            if (k == 'h' || k != cur.K) { if (cur.L.Count > 0) all.Add(cur); cur = (k, new()); }
            if (k != ' ') cur.L.Add(k switch { 'h' => t.TrimStart('#').Trim(), 'l' => t[2..].Trim(), 'q' => t[1..].Trim(), _ => t });
        }
        if (cur.L.Count > 0) all.Add(cur);
        return all;
    }

    /// <summary>A table's rows as cells (the "|---|" rule rows left out).</summary>
    static List<string[]> Rows(List<string> lines) =>
        lines.Select(l => l.Trim().Trim('|').Split('|').Select(c => c.Trim()).ToArray())
             .Where(r => !r.All(c => Rule.IsMatch(c))).ToList();

    static string Plain(string s) => Bold.Replace(s, "$1");

    static string Inline(string s)
    {
        var e = Bold.Replace(WebUtility.HtmlEncode(s), """<b style="font-weight:700;color:inherit">$1</b>""");   // (inherit: a page's own b colour can't hide it)
        return Url.Replace(e, m => $"""<a href="{m.Value}" target="_blank" rel="noopener" style="color:#8a6400;text-decoration:underline">{m.Value}</a>""");
    }

    /// <summary>The reply as HTML: inline styles and tables only, so it looks the same in Outlook, Gmail and on the site.</summary>
    public static string Html(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        var h = new StringBuilder();
        var text = $"font-family:{Font};font-size:15px;line-height:1.6;color:{Ink}";
        foreach (var (k, l) in Blocks(s.Trim()))
            switch (k)
            {
                case 'h':
                    h.Append($"""<div class="kg-title" style="margin:18px 0 8px;padding-bottom:4px;border-bottom:2px solid {Gold};font-family:{Font};font-size:17px;font-weight:700;color:{Navy}">{Inline(l[0])}</div>""");
                    break;
                case 'l':
                    h.Append($"""<ul class="kg-ink" style="margin:0 0 12px;padding-left:22px;{text}">""");
                    foreach (var i in l) h.Append($"""<li style="margin:0 0 5px">{Inline(i)}</li>""");
                    h.Append("</ul>");
                    break;
                case 'q':
                    h.Append($"""
                        <table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0" style="margin:0 0 12px"><tr>
                        <td class="kg-quote kg-ink" bgcolor="#eef5ec" style="background:#eef5ec;border-left:4px solid #3a7d44;padding:10px 14px;{text}">{string.Join("<br>", l.Select(Inline))}</td></tr></table>
                        """);
                    break;
                case 't':
                    var rows = Rows(l);
                    if (rows.Count == 0) break;
                    var cols = rows.Max(r => r.Length);
                    // a column of numbers (blanks and "–" allowed) is right-aligned, header included
                    var right = Enumerable.Range(0, cols).Select(c => c > 0 && rows.Skip(rows.Count > 1 ? 1 : 0)
                        .Select(r => c < r.Length ? Plain(r[c]) : "").Where(v => v is not ("" or "–" or "-"))
                        .ToList() is { Count: > 0 } vs && vs.All(v => Number.IsMatch(v) && v.Any(char.IsDigit))).ToArray();
                    h.Append($"""<div style="overflow-x:auto;margin:0 0 12px"><table cellpadding="0" cellspacing="0" border="0" width="100%" style="border-collapse:collapse;font-family:{Font};font-size:13px;line-height:1.4">""");
                    for (var r = 0; r < rows.Count; r++)
                    {
                        var head = r == 0 && rows.Count > 1;
                        var tint = head ? Navy : rows[r][0].StartsWith("**") ? "#fff4d6" : r % 2 == 0 ? "#f6f8fa" : "#ffffff";
                        h.Append($"""<tr bgcolor="{tint}" style="background:{tint}">""");
                        for (var c = 0; c < cols; c++)
                        {
                            var v = c < rows[r].Length ? rows[r][c] : "";
                            var align = right[c] ? "right" : "left";
                            h.Append(head
                                ? $"""<th align="{align}" style="padding:7px 9px;color:#ffffff;font-weight:600;text-align:{align};white-space:nowrap">{Inline(v)}</th>"""
                                : $"""<td align="{align}" class="kg-ink" style="padding:6px 9px;border-bottom:1px solid {Line};color:{Ink};text-align:{align};vertical-align:top">{Inline(v)}</td>""");
                        }
                        h.Append("</tr>");
                    }
                    h.Append("</table></div>");
                    break;
                default:
                    h.Append($"""<p class="kg-ink" style="margin:0 0 12px;{text}">{string.Join("<br>", l.Select(Inline))}</p>""");
                    break;
            }
        return h.ToString();
    }

    /// <summary>The reply as plain text (the email's text part): headings in capitals, tables in padded columns, no ** marks.</summary>
    public static string Text(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        var t = new StringBuilder();
        foreach (var (k, l) in Blocks(s.Trim()))
        {
            switch (k)
            {
                case 'h': t.AppendLine(Plain(l[0]).ToUpperInvariant()); break;
                case 'l': foreach (var i in l) t.AppendLine("- " + Plain(i)); break;
                case 'q': foreach (var i in l) t.AppendLine("> " + Plain(i)); break;
                case 't':
                    var rows = Rows(l).Select(r => r.Select(Plain).ToArray()).ToList();
                    var w = Enumerable.Range(0, rows.Count == 0 ? 0 : rows.Max(r => r.Length))
                        .Select(c => rows.Max(r => c < r.Length ? r[c].Length : 0)).ToArray();
                    foreach (var r in rows) t.AppendLine("  " + string.Join("  ", r.Select((v, c) => v.PadRight(w[c]))).TrimEnd());
                    break;
                default: foreach (var i in l) t.AppendLine(Plain(i)); break;
            }
            t.AppendLine();
        }
        return t.ToString().TrimEnd();
    }

    /// <summary>The first words of the reply, for the inbox preview line.</summary>
    public static string FirstLine(string? s) =>
        Text(s).Split('\n').Select(x => x.Trim()).FirstOrDefault(x => x.Length > 0) ?? "";

    /// <summary>A starting point for the reply box ("Insert a saved reply…"): every mark once.</summary>
    public const string Template = """
        Hi,

        Thank you for your question. Here is what we found.

        ## The short answer
        > Yes – no change is needed.

        ## The details
        | Item | Value | Note |
        |---|---|---|
        | First | 123 | plain row |
        | **Highlighted** | 456 | a bold first cell tints the row |

        - A bullet point, with **bold** words.
        - Another bullet. Links work too: https://orebrain.ca/map

        Regards,
        Ore Brain
        """;
}
