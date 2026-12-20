using System.Text.Encodings.Web;
using FindMyParty.Api.Common;
using FindMyParty.Api.Data;
using FindMyParty.Api.Identity;
using Microsoft.EntityFrameworkCore;

namespace FindMyParty.Api.Hosting;

/// <summary>
/// Tells the admins something waits for them, as ReportAlerts does for reports: a push to every Admin account and a mail
/// to the Bootstrap:AdminEmail addresses when mail is set up (Email:ApiKey). Best effort: never fails the request.
/// </summary>
public class AdminAlerts(AppDbContext db, INotifier notifier, IEmailSender mail, IConfiguration config, ILogger<AdminAlerts> logger)
{
    public async Task SendAsync(string type, string title, string body, object data, Guid? except = null, bool email = true)
    {
        try
        {
            var adminIds = await (
                from ur in db.UserRoles
                join r in db.Roles on ur.RoleId equals r.Id
                where r.Name == Roles.Admin
                select ur.UserId).ToListAsync();
            var ids = adminIds.Select(Guid.Parse).Where(id => id != except).ToList();
            if (ids.Count > 0) await notifier.SendAsync(new Push(ids, type, title, body, data), CancellationToken.None);
        }
        catch (Exception e)
        {
            logger.LogWarning(e, "Could not push {Type} to the admins", type);
        }

        if (!email || string.IsNullOrWhiteSpace(config["Email:ApiKey"]) || config["Bootstrap:AdminEmail"] is not { Length: > 0 } addresses) return;
        var text = $"{title}.\n\n{body}";
        var html = $"<p>{HtmlEncoder.Default.Encode(title)}.</p><p>{HtmlEncoder.Default.Encode(body)}</p>";
        foreach (var address in addresses.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await mail.SendAsync(address, $"FindMyParty: {title}", html, text, timeout.Token);
            }
            catch (Exception e)
            {
                logger.LogWarning(e, "Could not mail {Type} to an admin address", type);
            }
        }
    }
}
