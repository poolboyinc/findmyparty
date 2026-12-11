using FindMyParty.Api.Common;
using FindMyParty.Api.Data;
using FindMyParty.Api.Identity;
using FindMyParty.Api.Parties;
using FindMyParty.Api.Signs;
using Microsoft.EntityFrameworkCore;

namespace FindMyParty.Api.Friends;

/// <summary>
/// Reporting a person or content (a party, a venue, a sign), and the platform admin's answer: dismiss, switch the
/// owner's sharing off, ban them, or take the content down. Every new report tells the admins (ReportAlerts).
/// </summary>
public class ReportService(AppDbContext db, People people, TimeProvider time, ReportAlerts alerts, PartyCancellation cancellation)
{
    public const int ReportsPerDay = 10;
    /// <summary>A ban is a lockout that never ends (Identity reads any lockout in the future as locked).</summary>
    public static readonly DateTimeOffset Banned = new(9999, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    /// <summary>Reports anyone by id: a friend, someone who asked to be one, someone found in search.</summary>
    public async Task ReportAsync(Guid me, Guid reported, ReportInput input, CancellationToken ct)
    {
        if (reported == me) throw ApiException.Invalid("You cannot report yourself.");
        if (input.Reason is not { } reason || !UserReport.Reasons.Contains(reason))
            throw ApiException.Invalid("Pick a reason: harassment, fakeProfile, spam or other.");
        var note = Note(input.Note);
        var key = reported.ToString();
        if (!await db.Users.AnyAsync(u => u.Id == key, ct)) throw ApiException.NotFound("Person");

        await SaveAsync(new UserReport { ReporterId = me, ReportedUserId = reported, Reason = reason, Note = note }, ct);
    }

    /// <summary>Reports a party, venue or sign. Its owner becomes the reported person, so the admin can act on them too.</summary>
    public async Task ReportContentAsync(Guid me, ContentReportInput input, CancellationToken ct)
    {
        if (input.Kind is not { } kind || !UserReport.ContentKinds.Contains(kind))
            throw ApiException.Invalid("Kind is party, venue or sign.");
        if (input.TargetId is not { } targetId) throw ApiException.Invalid("Say what you are reporting (targetId).");
        if (input.Reason is not { } reason || !UserReport.ContentReasons.Contains(reason))
            throw ApiException.Invalid("Pick a reason: spam, offensive, misleading or other.");
        var note = Note(input.Note);

        var target = await TargetAsync(kind, targetId, ct) ?? throw ApiException.NotFound(kind switch { "party" => "Party", "venue" => "Venue", _ => "Sign" });
        if (target.OwnerId == me) throw ApiException.Invalid("You cannot report your own.");

        await SaveAsync(new UserReport { ReporterId = me, ReportedUserId = target.OwnerId, Reason = reason, Note = note, Kind = kind, TargetId = targetId }, ct);
    }

    private static string? Note(string? text)
    {
        var note = string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        if (note is { Length: > 500 }) throw ApiException.Invalid("A note is at most 500 characters.");
        return note;
    }

    private async Task SaveAsync(UserReport report, CancellationToken ct)
    {
        var now = Now;
        if (await db.Set<UserReport>().CountAsync(r => r.ReporterId == report.ReporterId && r.CreatedAt > now.AddDays(-1), ct) >= ReportsPerDay)
            throw FriendService.TooMany();

        report.Id = Guid.NewGuid();
        report.Status = UserReport.Open;
        report.CreatedAt = now;
        db.Set<UserReport>().Add(report);
        await db.SaveChangesAsync(ct);
        await alerts.NewReportAsync(report);
    }

    private record Target(Guid OwnerId, string Title);

    /// <summary>The content and who owns it; null when it does not exist. An owner whose account is gone is Guid.Empty.</summary>
    private async Task<Target?> TargetAsync(string kind, Guid id, CancellationToken ct)
    {
        switch (kind)
        {
            case "party":
                var party = await db.Parties.AsNoTracking().Where(p => p.Id == id && !p.IsDeleted).Select(p => new { p.HostId, p.Title }).FirstOrDefaultAsync(ct);
                return party is null ? null : new Target(party.HostId, party.Title);
            case "venue":
                var venue = await db.VenueProfiles.AsNoTracking().Where(v => v.Id == id).Select(v => new { v.UserId, v.VenueName }).FirstOrDefaultAsync(ct);
                return venue is null ? null : new Target(Guid.TryParse(venue.UserId, out var host) ? host : Guid.Empty, venue.VenueName);
            default:
                var sign = await db.Set<SignBooking>().AsNoTracking().Where(b => b.Id == id).Select(b => new { b.BookedByUserId, b.Text }).FirstOrDefaultAsync(ct);
                return sign is null ? null : new Target(sign.BookedByUserId, sign.Text);
        }
    }

    public async Task<List<AdminReport>> ListAsync(string? status, CancellationToken ct)
    {
        status ??= UserReport.Open;
        if (status is not (UserReport.Open or UserReport.Resolved)) throw ApiException.Invalid("Status is open or resolved.");

        var reports = await db.Set<UserReport>().AsNoTracking().Where(r => r.Status == status)
            .OrderByDescending(r => r.CreatedAt).Take(200).ToListAsync(ct);
        var reportedIds = reports.Select(r => r.ReportedUserId).Distinct().ToList();
        var open = await db.Set<UserReport>().Where(r => r.Status == UserReport.Open && reportedIds.Contains(r.ReportedUserId))
            .GroupBy(r => r.ReportedUserId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, ct);
        var persons = await people.PeopleAsync(reports.SelectMany(r => new[] { r.ReporterId, r.ReportedUserId }), ct);

        var titles = new Dictionary<Guid, string>();
        foreach (var r in reports.Where(r => r.TargetId is not null && !titles.ContainsKey(r.TargetId.Value)))
            if (await TargetTitleAsync(r.Kind, r.TargetId!.Value, ct) is { } title)
                titles[r.TargetId.Value] = title;

        string Handle(Guid id) => persons.TryGetValue(id, out var p) ? p.Handle : "deleted";
        return reports.Select(r => new AdminReport(r.Id, r.Reason, r.Note, r.CreatedAt, r.Status,
            new ReportPerson(r.ReporterId, Handle(r.ReporterId)),
            new ReportedPerson(r.ReportedUserId, Handle(r.ReportedUserId),
                persons.TryGetValue(r.ReportedUserId, out var reportedPerson) ? reportedPerson.DisplayName : "Deleted account",
                open.GetValueOrDefault(r.ReportedUserId)),
            r.Kind, r.TargetId, r.TargetId is { } t ? titles.GetValueOrDefault(t) : null)).ToList();
    }

    /// <summary>The title even of content already taken down, so the admin still sees what the report was about.</summary>
    private async Task<string?> TargetTitleAsync(string kind, Guid id, CancellationToken ct) => kind switch
    {
        "party" => await db.Parties.Where(p => p.Id == id).Select(p => p.Title).FirstOrDefaultAsync(ct),
        "venue" => await db.VenueProfiles.Where(v => v.Id == id).Select(v => v.VenueName).FirstOrDefaultAsync(ct),
        "sign" => await db.Set<SignBooking>().Where(b => b.Id == id).Select(b => b.Text).FirstOrDefaultAsync(ct),
        _ => null
    };

    /// <summary>
    /// Closes a report. `suspendSharing` switches the person's sharing off for good (they vanish from friends' maps at once);
    /// `ban` also locks the account, signs it out everywhere and remembers its email and sign-in subjects (hashed) so a
    /// deleted-and-recreated account is refused; `removeContent` (reports about content) cancels and hides a party,
    /// takes a sign down, or removes a venue's picture.
    /// </summary>
    public async Task ResolveAsync(Guid adminId, Guid reportId, ResolveInput input, CancellationToken ct)
    {
        if (input.Action is not { } action || !UserReport.Actions.Contains(action))
            throw ApiException.Invalid("Action is dismiss, suspendSharing, ban or removeContent.");
        var report = await db.Set<UserReport>().FirstOrDefaultAsync(r => r.Id == reportId, ct) ?? throw ApiException.NotFound("Report");
        if (action == "removeContent" && report.TargetId is null)
            throw ApiException.Invalid("This report is about a person, not content.");
        var now = Now;
        var key = report.ReportedUserId.ToString();

        if (action == "removeContent") await RemoveContentAsync(report.Kind, report.TargetId!.Value, ct);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (action is "suspendSharing" or "ban")
            await db.Users.Where(u => u.Id == key).ExecuteUpdateAsync(s => s
                .SetProperty(u => u.SharingSuspended, true)
                .SetProperty(u => u.ShareWithFriends, false), ct);
        if (action == "ban")
        {
            var stamp = Guid.NewGuid().ToString();
            await db.Users.Where(u => u.Id == key).ExecuteUpdateAsync(s => s
                .SetProperty(u => u.LockoutEnabled, true)
                .SetProperty(u => u.LockoutEnd, Banned)
                .SetProperty(u => u.SecurityStamp, stamp), ct);
            await db.RefreshTokens.Where(t => t.UserId == key && t.RevokedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now), ct);
            await Bans.RememberAsync(db, key, now, ct);
        }

        report.Status = UserReport.Resolved;
        report.Action = action;
        report.ResolvedByUserId = adminId;
        report.ResolvedAt = now;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private async Task RemoveContentAsync(string kind, Guid id, CancellationToken ct)
    {
        switch (kind)
        {
            case "party":
                var party = await db.Parties.FirstOrDefaultAsync(p => p.Id == id, ct);
                if (party is null || party.IsDeleted) return;
                // Guests holding passes hear it was cancelled; then it is gone from every list and page.
                if (party.Status is PartyStatus.Draft or PartyStatus.Published && party.EndsAt > Now)
                    await cancellation.CancelAsync(party, ct);
                party.Delete();
                await db.SaveChangesAsync(ct);
                break;
            case "sign":
                await db.Set<SignBooking>().Where(b => b.Id == id && (b.Status == SignBooking.PendingReview || b.Status == SignBooking.Approved))
                    .ExecuteUpdateAsync(s => s.SetProperty(b => b.Status, SignBooking.Rejected), ct);
                break;
            case "venue":
                await db.VenueProfiles.Where(v => v.Id == id).ExecuteUpdateAsync(s => s.SetProperty(v => v.ImageUrl, (string?)null), ct);
                break;
        }
    }
}
