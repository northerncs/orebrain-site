namespace OreBrain.Services;

/// <summary>
/// The two "? Ask" emails in the shared <see cref="EmailLayout"/>: the new-request notice to the owners and the answer/status
/// email to the sender. Kept apart from UserRequests.cs so the look can change without touching the request code.
/// Every link is absolute (the layout puts each on its own line in the plain text, so a mail app can't cut it).
/// </summary>
public static class RequestEmails
{
    /// <summary>"question", "feature request", "problem report" – for "New …" and "your …".</summary>
    /// <summary>A phone as typed → the digits (and a leading +) for a tel: link; an extension is dropped.</summary>
    public static string Tel(string phone) =>
        new string(System.Text.RegularExpressions.Regex.Replace(phone, @"\s*(x|ext\.?).*$", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
            .Where((ch, i) => char.IsDigit(ch) || (ch == '+' && i == 0)).ToArray());
    static string Noun(string kind) => kind switch { "question" => "question", "feature" => "feature request", "problem" => "problem report", _ => "request" };

    /// <summary>The inline picture of the new-request email: the page screenshot's cid and file (EnquiryMail attaches it).</summary>
    public const string ShotCid = "kg-page-shot";
    public static List<(string Cid, string Path)> InlinePictures(UserRequests.Row r, IWebHostEnvironment env) =>
        UserRequests.ShotPath(env, r) is { } p ? [(ShotCid, p)] : [];

    /// <summary>The new-request email to the owners (Smtp:To). Reply-to is the sender, so answering is one click. The attachment
    /// rows read each file's size and kind (PDF pages, picture size) from App_Data\request-files.</summary>
    public static (string Text, string Html) ToOwners(UserRequests.Row r, string site, IWebHostEnvironment env)
    {
        var kind = Noun(r.Kind);
        var page = string.IsNullOrEmpty(r.PageUrl) ? null : site + r.PageUrl;
        var map = r.MapUrl is null || site + r.MapUrl == page ? null : site + r.MapUrl;   // (the same link as the page: shown once)
        var pageTitle = string.IsNullOrWhiteSpace(r.PageTitle) ? r.PageUrl : r.PageTitle;
        var rows = new List<EmailRow>
        {
            r.Role == "Public"
                ? new("From", $"{r.UserName} · Public · {r.UserEmail}", "mailto:" + r.UserEmail)
                : new("From", $"{r.UserName} · {r.Role}"),
            new("Sent", $"{r.CreatedUtc:yyyy-MM-dd HH:mm} UTC"),
        };
        if (!string.IsNullOrWhiteSpace(r.UserPhone)) rows.Insert(1, new("Phone", r.UserPhone, "tel:" + Tel(r.UserPhone)));
        if (page is not null) rows.Add(new("Page", pageTitle, page));
        if (map is not null) rows.Add(new("Map view", "Open their map view", map));
        var e = new EmailLayout($"New {kind}" + (string.IsNullOrWhiteSpace(pageTitle) ? "" : $" · from {pageTitle}"), r.Subject)
            {
                Badge = $"Request #{r.Id}",
                Preheader = $"{r.UserName}: {r.Body}",
                Why = "You got this because someone used the “? Ask” button on orebrain.ca and you are an owner. Reply to this email to answer the sender.",
            }
            .Quote(r.Body)
            .Rows(rows);
        // the page as they saw it (kg-ask.js's automatic picture): in the email itself, so the problem is visible without signing in
        var shot = UserRequests.ShotPath(env, r) is null ? null : UserRequests.ShotOf(r);
        if (shot is not null)
            e.Picture(ShotCid, "Their screen", "The page as they saw it when they opened “? Ask”." + (map is null ? "" : " “Open their map view” above opens it live."),
                      $"{site}/Admin/Requests?id={r.Id}");
        return e
            .Files(UserRequests.PictureList(r).Where(n => n != shot).Select(n => UserRequests.PicturePath(env, r, n) is { } path
                ? EmailLayout.FileAt(path, UserRequests.ShownName(n), UserRequests.FileFacts(path))
                : new EmailFile(UserRequests.ShownName(n))))
            .Button($"{site}/Admin/Requests?id={r.Id}", $"Open request #{r.Id}", "Owners' sign-in needed.")
            .Build();
    }

    /// <summary>The sender's email when the owners reply or move their request on (ticket system, 2026-10-27): the new reply (if any),
    /// the status, a "See it here" link, and the button back to the ticket – their secret link, where they read the whole conversation
    /// and answer. <paramref name="closing"/>: the request was just closed (Completed / Declined).</summary>
    public static (string Text, string Html) ToSender(UserRequests.Row r, string site, string? reply, string ticketLink, bool closing = false)
    {
        var kind = Noun(r.Kind);
        var status = UserRequests.StatusLabel(r.Status);
        var answered = reply is not null;
        var title = closing ? (r.Status == "completed" ? $"Your {kind} is done" : $"Your {kind} is closed")
                  : answered ? $"Answer to your {kind}" : $"Update on your {kind}";
        var e = new EmailLayout(title, r.Subject)
        {
            Badge = $"Request #{r.Id}",
            Preheader = answered ? ReplyFormat.FirstLine(reply) : $"Your request is now: {status}.",
            Why = r.Role == "Public"
                ? "You got this because you sent us a request with the “? Ask” button on orebrain.ca. Keep this email: its button is your link to this request."
                : "You got this because you sent a request from the Ore Brain site.",
        };
        e.Text(r.Role == "Public" ? $"Hello {r.UserName}, thank you for your {kind} on orebrain.ca." : $"Hello {r.UserName}, the owners have {(answered ? "answered" : "updated")} your request.");
        if (answered && ReplyFormat.HasFormatting(reply)) e.Heading("The owners' reply").Rich(reply);
        else if (answered) e.Heading("The owners' reply").Quote(reply);
        var rows = new List<EmailRow> { new("Your request", r.Subject), new("Status", status) };
        if (r.ReplyLink is not null) rows.Add(new("See it here", "Open the page that shows it", site + r.ReplyLink));
        e.Rows(rows);
        e.Button(ticketLink, closing ? "Not quite right? Answer here" : "Answer or see the conversation",
            closing ? "Answering opens your request again." : "No sign-in needed – this link is just for you, so please don't share it.");
        if (r.Role != "Public") e.Rows(new EmailRow("My requests", "All your requests (sign in first)", $"{site}/DataRoom/Requests"));
        return e.Build();
    }

    /// <summary>The owners' email when the sender answers in the conversation. Reply-to is the sender; the button opens the ticket.</summary>
    public static (string Text, string Html) SenderReplied(UserRequests.Row r, UserRequests.Message m, string site, IWebHostEnvironment env) =>
        new EmailLayout($"New reply on a {Noun(r.Kind)}", r.Subject)
            {
                Badge = $"Request #{r.Id}",
                Preheader = $"{r.UserName}: {m.Body}",
                Why = "You got this because the sender answered in a request's conversation on orebrain.ca and you are an owner.",
            }
            .Text($"{r.UserName} ({(r.Role == "Partner" ? "Investor" : r.Role)}) answered{(UserRequests.IsClosed(r.Status) ? " – the request was closed, so it is open again" : "")}:")
            .Quote(m.Body)
            .Files(UserRequests.FileList(m).Select(n => Path.Combine(UserRequests.FilesDir(env, r.Id), n)).Select(p => File.Exists(p)
                ? EmailLayout.FileAt(p, UserRequests.ShownName(Path.GetFileName(p)), UserRequests.FileFacts(p))
                : new EmailFile(UserRequests.ShownName(Path.GetFileName(p)))))
            .Button($"{site}/Admin/Requests?id={r.Id}", $"Open request #{r.Id}", "Owners' sign-in needed.")
            .Build();
}
