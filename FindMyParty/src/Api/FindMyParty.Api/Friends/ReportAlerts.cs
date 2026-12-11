using System.Text.Encodings.Web;
using FindMyParty.Api.Common;
using FindMyParty.Api.Data;
using FindMyParty.Api.Identity;
using Microsoft.EntityFrameworkCore;

namespace FindMyParty.Api.Friends;

/// <summary>
/// Tells the admins a report came in, so it is looked at within a day: a push to every Admin account, and a mail to the
/// Bootstrap:AdminEmail addresses when mail is set up (Email:ApiKey). Best effort: never fails the report.
/// </summary>
public class ReportAlerts(AppDbContext db, INotifier notifier, IEmailSender mail, IConfiguration config, ILogger<ReportAlerts> logger)
{
    public const string PushType = "report_filed";

    public async Task NewReportAsync(UserReport report)
    {
        var what = report.Kind == UserReport.UserKind ? "a person" : $"a {report.Kind}";
        var title = $"New report about {what}";
        var body = $"Reason: {report.Reason}. Review it in the admin reports.";

        try
        {
            var adminIds = await (
                from ur in db.UserRoles
                join r in db.Roles on ur.RoleId equals r.Id
                where r.Name == Roles.Admin
                select ur.UserId).ToListAsync();
            var ids = adminIds.Select(Guid.Parse).Where(id => id != report.ReporterId).ToList();
            if (ids.Count > 0)
                await notifier.SendAsync(new Push(ids, PushType, title, body, new { reportId = report.Id }), CancellationToken.None);
        }
        catch (Exception e)
        {
            logger.LogWarning(e, "Could not push report {ReportId} to the admins", report.Id);
        }

        if (string.IsNullOrWhiteSpace(config["Email:ApiKey"]) || config["Bootstrap:AdminEmail"] is not { Length: > 0 } addresses) return;
        var text = $"{title}.\n\n{body}\n\nReport id: {report.Id}";
        var html = $"<p>{HtmlEncoder.Default.Encode(title)}.</p><p>{HtmlEncoder.Default.Encode(body)}</p><p>Report id: {report.Id}</p>";
        foreach (var address in addresses.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await mail.SendAsync(address, $"FindMyParty: {title}", html, text, timeout.Token);
            }
            catch (Exception e)
            {
                logger.LogWarning(e, "Could not mail report {ReportId} to an admin address", report.Id);
            }
        }
    }
}
