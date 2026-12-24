using System.Net;
using System.Net.Mail;
using OreBrain.Data;

namespace OreBrain.Services;

/// <summary>
/// Emails the owners when the contact form saves an enquiry. Settings in the "Smtp" section:
/// Host, Port (587), User, Password, From, To (info@orebrain.ca), EnableSsl (true).
/// The password never goes in appsettings.json (it is published): it is a database setting, typed in on Admin › Mail and kept
/// encrypted (<see cref="MailSettings"/>); Smtp:Password from configuration (an environment variable) is used only when none is stored. With no Host set, nothing is sent – the enquiry is still saved and
/// listed under Admin → Enquiries, which stays the record either way.
/// </summary>
public class EnquiryMail(IConfiguration cfg, ILogger<EnquiryMail> log, IWebHostEnvironment env)
{
    /// <summary>Sends only once the host, sender and password are all set (the password comes from user-secrets / the server).</summary>
    public bool Configured => !string.IsNullOrWhiteSpace(cfg["Smtp:Host"]) && !string.IsNullOrWhiteSpace(Password)
                              && !string.IsNullOrWhiteSpace(cfg["Smtp:User"]);

    /// <summary>Admin › Mail's stored password first, then configuration.</summary>
    string? Password => MailSettings.Password ?? cfg["Smtp:Password"];

    /// <summary>Why the last <see cref="SendTextAsync"/> didn't send: "not set up" or the mail server's error message (never the
    /// password). Partner applications write it into their mail log so Admin can see what went wrong.</summary>
    public string? LastError { get; private set; }

    /// <summary>Any other notice (partner applications, reminders, welcome): plain text to one or more addresses. Returns false when
    /// mail isn't set up or the send failed (logged); the caller's database row stays the record either way.
    /// With <paramref name="html"/> the mail carries both: mail apps show the HTML, and fall back to the plain text.
    /// <paramref name="pictures"/>: files the HTML shows inline as cid: images (a request's page screenshot), each attached only when
    /// the HTML uses its cid and the file is there.</summary>
    public async Task<bool> SendTextAsync(IEnumerable<string> to, string subject, string body, string? replyTo = null, string? replyName = null,
        string? html = null, IEnumerable<(string Cid, string Path)>? pictures = null)
    {
        var list = to.Where(a => !string.IsNullOrWhiteSpace(a)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (!Configured || list.Count == 0)
        {
            LastError = "mail not set up (Smtp Host/User/Password)";
            log.LogInformation("Mail not sent ({Subject}): Smtp Host/User/Password not all set", subject); return false;
        }
        var s = cfg.GetSection("Smtp");
        try
        {
            using var msg = new MailMessage { Subject = subject, Body = body };
            Address(msg, s, replyTo, replyName);
            foreach (var a in list) msg.To.Add(a);
            if (html is not null) msg.AlternateViews.Add(HtmlView(html, pictures));
            using var smtp = new SmtpClient(s["Host"], s.GetValue("Port", 587)) { EnableSsl = s.GetValue("EnableSsl", true) };
            if (!string.IsNullOrEmpty(s["User"])) smtp.Credentials = new NetworkCredential(s["User"], Password);
            await smtp.SendMailAsync(msg);
            LastError = null;
            return true;
        }
        catch (Exception ex)
        {
            LastError = System.Text.RegularExpressions.Regex.Replace(
                ex.InnerException is { } inner ? ex.Message + " – " + inner.Message : ex.Message, @"\s+", " ");
            log.LogError(ex, "Mail failed: {Subject}", subject);
            return false;
        }
    }

    /// <summary>The HTML part, with the logo of <see cref="EmailLayout"/> (and any <paramref name="pictures"/>) attached inline when
    /// the page uses it.</summary>
    AlternateView HtmlView(string html, IEnumerable<(string Cid, string Path)>? pictures = null)
    {
        var view = AlternateView.CreateAlternateViewFromString(html, System.Text.Encoding.UTF8, "text/html");
        var logo = Path.Combine(env.WebRootPath ?? Path.Combine(env.ContentRootPath, "wwwroot"), EmailLayout.LogoFile);
        if (html.Contains("cid:" + EmailLayout.LogoCid) && File.Exists(logo))
            view.LinkedResources.Add(new LinkedResource(logo, "image/png") { ContentId = EmailLayout.LogoCid });
        foreach (var (cid, path) in pictures ?? [])
            if (html.Contains("cid:" + cid) && File.Exists(path))
                view.LinkedResources.Add(new LinkedResource(path, Path.GetExtension(path).ToLowerInvariant() switch
                    { ".png" => "image/png", ".webp" => "image/webp", _ => "image/jpeg" }) { ContentId = cid });
        return view;
    }

    /// <summary>The contact-form notice to the owners.</summary>
    public static (string Text, string Html) EnquiryEmail(Enquiry e, string adminUrl) =>
        new EmailLayout(e.WantsSiteVisit ? "Site-visit request · contact form" : "New enquiry · contact form",
                        string.IsNullOrWhiteSpace(e.Company) ? e.Name : $"{e.Name}, {e.Company}")
            { Badge = "Enquiry #" + e.Id, Why = "You got this because someone used the contact form on orebrain.ca. Reply to this email to answer them." }
            .Quote(e.Message)
            .Rows(new EmailRow("From", e.Email, "mailto:" + e.Email), new("Phone", e.Phone, string.IsNullOrWhiteSpace(e.Phone) ? null : "tel:" + e.Phone),
                  new("Site visit", e.WantsSiteVisit ? "Yes" : "No"), new("Sent", $"{e.UtcTime.ToLocalTime():yyyy-MM-dd HH:mm}"))
            .Button(adminUrl, "Open the inbox", "Owners' sign-in needed. Reply to this email to answer them directly.")
            .Build();

    /// <summary>Who an email is from and who a reply goes to (owner 2026-10-23: "From clients who have an email change the reply email
    /// to theirs"). A client's email to the owners shows "Jane Prospector via Ore Brain" and Reply goes to the client; any other
    /// email (to a client, or with no client address) replies to the owners (Smtp:To), never to the sending mailbox.</summary>
    static void Address(MailMessage msg, IConfigurationSection s, string? clientEmail, string? clientName)
    {
        var owners = s["To"] ?? "info@orebrain.ca";
        var fromAddr = s["From"] ?? owners;
        var client = !string.IsNullOrWhiteSpace(clientEmail) && MailAddress.TryCreate(clientEmail.Trim(), clientName, out var c)
                     && !c.Address.Equals(owners, StringComparison.OrdinalIgnoreCase) && !c.Address.Equals(fromAddr, StringComparison.OrdinalIgnoreCase) ? c : null;
        var who = client is null ? null : string.IsNullOrWhiteSpace(clientName) ? client.Address : clientName.Trim();
        msg.From = new MailAddress(fromAddr, who is null ? "Ore Brain" : $"{who} via Ore Brain");
        msg.ReplyToList.Clear();
        msg.ReplyToList.Add(client ?? new MailAddress(owners, "Ore Brain"));
    }

    public async Task SendAsync(Enquiry e, string adminUrl)
    {
        if (!Configured) { log.LogInformation("Enquiry {Id} saved; Smtp Host/User/Password not all set, so no email sent", e.Id); return; }
        var s = cfg.GetSection("Smtp");
        var to = s["To"] ?? "info@orebrain.ca";
        var (text, html) = EnquiryEmail(e, adminUrl);
        try
        {
            using var msg = new MailMessage(s["From"] ?? to, to)
            {
                Subject = (e.WantsSiteVisit ? "Site-visit request" : "Website enquiry") + $" from {e.Name}" +
                          (string.IsNullOrWhiteSpace(e.Company) ? "" : $" ({e.Company})"),
                Body = text,
            };
            Address(msg, s, e.Email, e.Name);
            msg.AlternateViews.Add(HtmlView(html));
            using var smtp = new SmtpClient(s["Host"], s.GetValue("Port", 587)) { EnableSsl = s.GetValue("EnableSsl", true) };
            if (!string.IsNullOrEmpty(s["User"])) smtp.Credentials = new NetworkCredential(s["User"], Password);
            await smtp.SendMailAsync(msg);
        }
        catch (Exception ex)
        {
            // never lose the enquiry over a mail problem: it is already saved
            log.LogError(ex, "Enquiry {Id} saved but the notification email failed", e.Id);
        }
    }
}
