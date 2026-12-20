using System.Text.Encodings.Web;
using FindMyParty.Api.Common;

namespace FindMyParty.Api.Hosting;

/// <summary>The mails hosts and applicants get, in the password-reset mail's look. Sending is best effort: a failure is logged.</summary>
public class HostMail(IEmailSender mail, ILogger<HostMail> logger)
{
    public const string ApprovedSubject = "You're in — FindMyParty";
    public const string RejectedSubject = "Your FindMyParty host application";

    public Task ApprovedAsync(string? to, string venueName) => SendAsync(to, ApprovedSubject,
        "You're in",
        [
            $"{venueName} is on FindMyParty. Open the app and go to Me → Switch to host to set up your first night.",
            "We look at your first two nights before they go live. After that, they go live as soon as you publish.",
        ],
        $"""
        {venueName} is on FindMyParty.

        Open the app and go to Me → Switch to host to set up your first night.

        We look at your first two nights before they go live. After that, they go live as soon as you publish.
        """);

    public Task RejectedAsync(string? to, string venueName, string reason) => SendAsync(to, RejectedSubject,
        "Not this time",
        [
            $"We could not approve {venueName} for hosting on FindMyParty.",
            $"Reason: {reason}",
            "You can apply again from the app.",
        ],
        $"""
        We could not approve {venueName} for hosting on FindMyParty.

        Reason: {reason}

        You can apply again from the app.
        """);

    public Task PartyRejectedAsync(string? to, string partyTitle, string reason) => SendAsync(to, $"{partyTitle} was not published — FindMyParty",
        "Your night needs a change",
        [
            $"We did not publish {partyTitle} yet.",
            $"Reason: {reason}",
            "It is a draft again: change it in the app and publish it once more.",
        ],
        $"""
        We did not publish {partyTitle} yet.

        Reason: {reason}

        It is a draft again: change it in the app and publish it once more.
        """);

    private async Task SendAsync(string? to, string subject, string heading, string[] paragraphs, string text)
    {
        if (string.IsNullOrWhiteSpace(to)) return;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await mail.SendAsync(to, subject, Html(heading, paragraphs), text, timeout.Token);
        }
        catch (Exception e)
        {
            logger.LogWarning(e, "Mail '{Subject}' was not sent", subject);
        }
    }

    private static string Html(string heading, string[] paragraphs)
    {
        var body = string.Concat(paragraphs.Select((p, i) =>
            $"""<p style="margin:0 0 {(i == paragraphs.Length - 1 ? 0 : 16)}px;color:#a9a4bd">{HtmlEncoder.Default.Encode(p)}</p>"""));
        return $"""
            <!doctype html>
            <html lang="en">
            <body style="margin:0;padding:32px 16px;background:#07060d;color:#f4f2fa;font:16px/1.5 -apple-system,BlinkMacSystemFont,'Segoe UI',Roboto,sans-serif">
            <div style="max-width:28rem;margin:0 auto">
            <h1 style="font-size:22px;margin:0 0 12px">{HtmlEncoder.Default.Encode(heading)}</h1>
            {body}
            </div>
            </body>
            </html>
            """;
    }
}
