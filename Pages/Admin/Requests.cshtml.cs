using OreBrain.Data;
using OreBrain.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace OreBrain.Pages.Admin;

/// <summary>Admin → Requests: users' questions, feature requests and problem reports from the "? Ask" panel (Services/UserRequests.cs,
/// Knowledge Base\93). Rebuilt 2026-10-23 from the owner's approved mock-up ("the whole backend is a good start … needs to be much
/// better"): an inbox (search, status filters with counts, type filter, a preview line and attachment thumbnails, tick several to
/// close or decline) and one request in two columns – the request, its attachments, where they were in plain words and its history
/// on the left; the answer panel (status, reply with saved replies, email, FAQ, note, "Save and next") and "Hand to Claude" on the right.
/// Since 2026-10-27 a ticket (owner: "we can respond to the 'ticket' and then they can respond to us … At the end we can mark as
/// complete or not"): the conversation under the request, each reply added to it and emailed with the sender's link back, and
/// "Close as Completed / Declined" (an optional closing email) or "Open again".</summary>
public class RequestsModel(AppDbContext db, IWebHostEnvironment env, EnquiryMail mail, IConfiguration cfg) : PageModel
{
    public List<UserRequests.Row> Rows { get; private set; } = [];
    public UserRequests.Row? Open { get; private set; }
    public List<UserRequests.Note> Notes { get; private set; } = [];
    /// <summary>the conversation (ticket system, 2026-10-27): the request itself first, then replies and answers</summary>
    public List<UserRequests.Message> Messages { get; private set; } = [];
    public string Claude { get; private set; } = "";
    /// <summary>the sender's private link to the ticket (to paste into your own email when mail is off); null for an owner's own request</summary>
    public string? SenderLink { get; private set; }
    /// <summary>other requests sharing words or the selected item (phase 2: duplicates are spotted by eye, never merged)</summary>
    public List<(UserRequests.Row Row, int Score)> Similar { get; private set; } = [];
    public string Filter { get; private set; } = "open";
    public string? Query { get; private set; }
    public string? Type { get; private set; }
    /// <summary>how many requests each filter holds (before the search and type filter)</summary>
    public Dictionary<string, int> Counts { get; private set; } = [];
    /// <summary>the open requests before and after this one (newest first) – the arrows and "Save and next"</summary>
    public int? PrevId { get; private set; }
    public int? NextId { get; private set; }
    [TempData] public string? Flash { get; set; }

    public static readonly (string Key, string Label)[] Filters =
        [("open", "All open"), .. UserRequests.Statuses, ("all", "All")];   // (owner 2026-11-04: the usual ticket statuses, Closed included)
    static bool IsOpen(UserRequests.Row r) => !UserRequests.IsClosed(r.Status);
    static bool InFilter(UserRequests.Row r, string f) => f switch { "all" => true, "open" => IsOpen(r), _ => r.Status == f };

    public async Task<IActionResult> OnGetAsync(int? id, string? show, string? q, string? type)
    {
        Filter = Filters.Any(x => x.Key == show) ? show! : "open";
        Query = string.IsNullOrWhiteSpace(q) ? null : q.Trim();
        Type = UserRequests.Kinds.Any(k => k.Key == type) ? type : null;
        var all = await UserRequests.AllAsync(db);
        Counts = Filters.ToDictionary(f => f.Key, f => all.Count(r => InFilter(r, f.Key)));
        Rows = all.Where(r => InFilter(r, Filter) && (Type is null || r.Kind == Type) && (Query is null || Matches(r, Query))).ToList();
        if (id is { } i)
        {
            Open = await UserRequests.GetAsync(db, i);
            if (Open is null) return NotFound();
            Notes = await UserRequests.NotesAsync(db, i);
            Messages = await UserRequests.MessagesAsync(db, i);
            if (Open.Role != "Owner") SenderLink = await UserRequests.SenderLinkAsync(db, Open, Seo.LinkBase(HttpContext));
            Similar = UserRequests.Similar(Open, all);
            Claude = await UserRequests.ClaudeReportAsync(db, env, Open, Notes, Seo.LinkBase(HttpContext), Messages);
            var open = all.Where(IsOpen).ToList();
            var at = open.FindIndex(r => r.Id == i);
            if (at >= 0) { PrevId = at > 0 ? open[at - 1].Id : null; NextId = at < open.Count - 1 ? open[at + 1].Id : null; }
            else NextId = open.FirstOrDefault()?.Id;   // (a closed request: "next" is the newest open one)
        }
        return Page();
    }

    /// <summary>The search: subject, text, sender's name or email, the page, the selected item, or "#12".</summary>
    static bool Matches(UserRequests.Row r, string q) =>
        q.TrimStart('#') == r.Id.ToString() ||
        new[] { r.Subject, r.Body, r.UserName, r.UserEmail, r.PageTitle, r.PageUrl, r.Selected, r.ReplyToUser }
            .Any(s => s?.Contains(q, StringComparison.OrdinalIgnoreCase) == true);

    /// <param name="reply">a new reply to the sender: added to the conversation (the box is empty again afterwards)</param>
    /// <param name="emailUser">email the sender (ticked by default): a new reply, or the request closed – with the link back to the ticket.
    /// A status change on its own (e.g. to In progress) is not emailed.</param>
    /// <param name="close">"Close as Completed" / "Close as Declined" (or "reopen"): sets the status, overriding the status chips</param>
    /// <param name="nextId">"Save and next": the open request to go to after saving</param>
    public async Task<IActionResult> OnPostAsync(int id, string? status, string? reply, string? note, string? link, bool faqOn,
                                                 string? faqQuestion, string? faqAnswer, bool emailUser, string? close, int? nextId)
    {
        if (await UserRequests.GetAsync(db, id) is not { } before) return NotFound();
        var by = User.Identity?.Name ?? "owner";
        if (close is "completed" or "declined" or "closed") status = close;
        else if (close is "reopen") status = "reviewing";
        reply = string.IsNullOrWhiteSpace(reply) ? null : reply;
        if (reply is not null && status is null or "new" or "replied") status = "reviewing";   // (answered: no longer new)
        var changed = await UserRequests.UpdateAsync(db, id, by, status, reply, note, link, faqOn, faqQuestion, faqAnswer);
        var r = (await UserRequests.GetAsync(db, id))!;
        var closing = changed.Status && UserRequests.IsClosed(r.Status) && !UserRequests.IsClosed(before.Status);
        Flash = closing ? $"#{id} closed as {UserRequests.StatusLabel(r.Status).ToLowerInvariant()}." : close is "reopen" ? $"#{id} opened again." : $"#{id} saved.";
        // the reply joins the conversation; the email goes for a new reply or a close (owner 2026-10-27: "Emails go out when we respond")
        var send = emailUser && (reply is not null || closing);
        if (reply is not null || send)
        {
            var (_, emailed) = await UserRequests.OwnerReplyAsync(db, mail, cfg, r, by, reply, send, Seo.LinkBase(HttpContext), closing);
            if (r.Role == "Owner") Flash += reply is null ? "" : " Added to the conversation. (An owner's own request – no email sent.)";
            else if (!send) Flash += reply is null ? "" : " Reply added to the conversation – not emailed (the box was unticked).";
            else if (emailed) Flash += $" Emailed to {r.UserEmail}, with their link back to the request.";
            else Flash += " But the email to the sender didn't go (mail is off or failed). " +
                          (r.Role == "Public" ? $"Please answer {r.UserEmail} from your own mail." : "They'll still see it on My requests.");
        }
        if (faqOn && (string.IsNullOrWhiteSpace(faqQuestion) || string.IsNullOrWhiteSpace(faqAnswer)))
            Flash += " The FAQ needs both a question and an answer, so it isn't shown yet.";
        return Redirect(nextId is { } n && n != id ? $"/Admin/Requests?id={n}" : $"/Admin/Requests?id={id}");
    }

    /// <summary>"Email this reply": sends a reply that is in the conversation but wasn't emailed (one sent up from the owners' PC).</summary>
    public async Task<IActionResult> OnPostEmailReplyAsync(int id, int messageId)
    {
        if (await UserRequests.GetAsync(db, id) is not { } r) return NotFound();
        if ((await UserRequests.MessagesAsync(db, id)).FirstOrDefault(m => m.Id == messageId) is not { } m) return NotFound();
        Flash = await UserRequests.EmailOwnerMessageAsync(db, mail, cfg, r, m, Seo.LinkBase(HttpContext))
            ? $"Emailed to {r.UserEmail}, with their link back to the request."
            : "The email didn't go (mail is off or failed, or it was already sent).";
        return Redirect($"/Admin/Requests?id={id}");
    }

    /// <summary>Tick several in the list → Completed or Declined together (each change kept in its history; no emails).</summary>
    public async Task<IActionResult> OnPostBulkAsync(int[] ids, string? status, string? show)
    {
        if (UserRequests.Statuses.Any(s => s.Key == status) && status is not ("new" or "replied") && ids.Length > 0)
        {
            var by = User.Identity?.Name ?? "owner";
            foreach (var i in ids.Distinct())
                if (await UserRequests.GetAsync(db, i) is { } r)
                    await UserRequests.UpdateAsync(db, i, by, status, r.ReplyToUser, "(changed with others from the list)", r.ReplyLink, r.FaqOn, r.FaqQuestion, r.FaqAnswer);
            Flash = $"{ids.Distinct().Count()} request{(ids.Length == 1 ? "" : "s")} marked {UserRequests.StatusLabel(status).ToLowerInvariant()}.";
        }
        return Redirect("/Admin/Requests" + (show is { Length: > 0 } ? "?show=" + Uri.EscapeDataString(show) : ""));
    }

    /// <summary>The reply box's preview: the reply as the sender will see it (ReplyFormat; nothing saved).</summary>
    public IActionResult OnPostPreview(string? reply) =>
        Content(ReplyFormat.HasFormatting(reply) ? ReplyFormat.Html(reply)
            : $"""<p style="white-space:pre-wrap;margin:0">{System.Net.WebUtility.HtmlEncode(reply ?? "")}</p>""", "text/html");

    /// <summary>"Open their view": the map as the submitter saw it – the view drop-down's cookie set to their level (a partner's request
    /// opens in the Partner view), then their /map address.</summary>
    public async Task<IActionResult> OnGetTheirViewAsync(int id)
    {
        if (await UserRequests.GetAsync(db, id) is not { MapUrl: { } url } r || !url.StartsWith("/map", StringComparison.OrdinalIgnoreCase)) return NotFound();
        if (r.Role == "Owner") Response.Cookies.Delete("kg_view", new() { Path = "/" });
        else Response.Cookies.Append("kg_view", r.Role == "Public" ? "public" : "partner", new() { Path = "/", SameSite = SameSiteMode.Lax });
        return LocalRedirect(url);
    }

    /// <summary>An attachment sent with a request (owners only – the Admin folder policy): a picture or PDF shown in the browser,
    /// ?download=1 (or any other type) saved with the sender's file name – in the Owner view only (UserRequests.Send).</summary>
    public async Task<IActionResult> OnGetPictureAsync(int id, string name, string? download)
    {
        if (await UserRequests.GetAsync(db, id) is not { } r || await UserRequests.FilePathAsync(db, env, r, name) is not { } path) return NotFound();
        await UserRequests.Send(HttpContext, path, download is "1" or "true").ExecuteAsync(HttpContext);
        return new EmptyResult();
    }
}
