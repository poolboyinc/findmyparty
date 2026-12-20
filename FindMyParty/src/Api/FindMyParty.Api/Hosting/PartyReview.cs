using FindMyParty.Api.Common;
using FindMyParty.Api.Data;
using FindMyParty.Api.Demo;
using FindMyParty.Api.Identity;
using FindMyParty.Api.Parties;
using Microsoft.EntityFrameworkCore;

namespace FindMyParty.Api.Hosting;

/// <summary>
/// A new host's first parties are checked before they go live. Publishing one sends it to review (InReview: seen by its
/// host and the admins only, not bookable); an admin approves it (Published, followers told) or sends it back to draft
/// with a reason. Once TrustedAfter of a host's parties were approved, theirs go live at once. Admins and demo hosts
/// never wait.
/// </summary>
public class PartyReview(
    AppDbContext db,
    PartyPublisher publisher,
    AdminAlerts alerts,
    HostMail mail,
    INotifier notifier,
    TimeProvider time,
    ILogger<PartyReview> logger)
{
    public const int TrustedAfter = 2;
    public const string NeededPush = "party_review_needed";
    public const string ApprovedPush = "party_review_approved";
    public const string RejectedPush = "party_review_rejected";

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    /// <summary>Does this host's next party wait for an admin?</summary>
    public async Task<bool> NeededForAsync(Guid hostId, CancellationToken ct = default)
    {
        var key = hostId.ToString();
        var host = await db.Users.AsNoTracking().Where(u => u.Id == key).Select(u => new { u.Email, u.PartiesApproved }).FirstOrDefaultAsync(ct);
        if (host is null || host.PartiesApproved >= TrustedAfter || DemoSeeder.IsDemoEmail(host.Email)) return false;
        var isAdmin = await (
            from ur in db.UserRoles
            join r in db.Roles on ur.RoleId equals r.Id
            where ur.UserId == key && r.Name == Roles.Admin
            select ur.UserId).AnyAsync(ct);
        return !isAdmin;
    }

    /// <summary>
    /// Publishing as the host asked: live at once, or into review for a new host. The caller has checked the party is
    /// theirs. 400 when it is not a draft or has already started.
    /// </summary>
    public async Task PublishAsync(Party party, CancellationToken ct)
    {
        var review = await NeededForAsync(party.HostId, ct);
        try
        {
            if (review) party.SubmitForReview(Now);
            else party.Publish(Now);
        }
        catch (InvalidOperationException)
        {
            throw ApiException.Invalid("Party cannot be published in its current state.", "party_not_publishable");
        }
        await db.SaveChangesAsync(ct);

        if (review)
        {
            var venue = await VenueNameAsync(party.VenueId, ct);
            await alerts.SendAsync(NeededPush, "A party waits for review",
                $"{(venue is null ? "" : venue + ": ")}{party.Title}. Review it in the admin party reviews.", new { partyId = party.Id },
                except: party.HostId, email: false);
        }
        else
        {
            await publisher.TellFollowersAsync(party, ct);
        }
    }

    /// <summary>Parties waiting for review, oldest request first.</summary>
    public async Task<List<ReviewPartyResponse>> ListAsync(CancellationToken ct)
    {
        var parties = await db.Parties.AsNoTracking()
            .Where(p => p.Status == PartyStatus.InReview && !p.IsDeleted)
            .OrderBy(p => p.ReviewRequestedAt).ThenBy(p => p.StartsAt)
            .Take(200)
            .ToListAsync(ct);
        var acts = await Lineup.ForAsync(db, parties.Select(p => p.Id).ToList(), ct);

        var hostKeys = parties.Select(p => p.HostId.ToString()).Distinct().ToList();
        var hosts = await db.Users.AsNoTracking().Where(u => hostKeys.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.UserName, ct);
        var venueIds = parties.Where(p => p.VenueId != null).Select(p => p.VenueId!.Value).Distinct().ToList();
        var venues = await db.VenueProfiles.AsNoTracking().Where(v => venueIds.Contains(v.Id)).ToDictionaryAsync(v => v.Id, v => v.VenueName, ct);

        return parties.Select(p =>
        {
            var r = HostParty.Fill(new ReviewPartyResponse(), p, acts.GetValueOrDefault(p.Id) ?? []);
            r.Host = new ReviewHostDto(p.HostId, hosts.GetValueOrDefault(p.HostId.ToString()) ?? "",
                p.VenueId is { } v ? venues.GetValueOrDefault(v) : null);
            return r;
        }).ToList();
    }

    /// <summary>404, 409 party_not_in_review, 409 party_over (ended while it waited).</summary>
    public async Task ApproveAsync(Guid id, CancellationToken ct)
    {
        var party = await InReviewAsync(id, ct);
        if (party.EndsAt <= Now) throw ApiException.Conflict("This party is over.", "party_over");
        party.ApproveReview();
        // Only one admin's decision counts, even if two arrive together.
        if (await db.Parties.Where(p => p.Id == id && p.Status == PartyStatus.InReview)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, PartyStatus.Published), ct) == 0)
            throw NotInReview();
        // Counted once per approval and never taken back: a host trusted once stays trusted.
        var hostKey = party.HostId.ToString();
        await db.Users.Where(u => u.Id == hostKey).ExecuteUpdateAsync(s => s.SetProperty(u => u.PartiesApproved, u => u.PartiesApproved + 1), ct);

        await publisher.TellFollowersAsync(party, ct);
        await PushAsync(party.HostId, ApprovedPush, $"{party.Title} is live", "Guests can find it and take passes now.", new { partyId = party.Id });
    }

    /// <summary>Back to draft with a reason (1–300 characters). 404, 409 party_not_in_review, 400 invalid.</summary>
    public async Task RejectAsync(Guid id, string? reason, CancellationToken ct)
    {
        var why = HostApplicationService.Reason(reason);
        var party = await InReviewAsync(id, ct);
        party.RejectReview();
        if (await db.Parties.Where(p => p.Id == id && p.Status == PartyStatus.InReview)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, PartyStatus.Draft), ct) == 0)
            throw NotInReview();

        var hostKey = party.HostId.ToString();
        var email = await db.Users.Where(u => u.Id == hostKey).Select(u => u.Email).FirstOrDefaultAsync(ct);
        await mail.PartyRejectedAsync(email, party.Title, why);
        await PushAsync(party.HostId, RejectedPush, $"{party.Title} needs a change", why, new { partyId = party.Id, reason = why });
    }

    private async Task<Party> InReviewAsync(Guid id, CancellationToken ct)
    {
        var party = await db.Parties.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id && !p.IsDeleted, ct) ?? throw ApiException.NotFound("Party");
        if (party.Status != PartyStatus.InReview) throw NotInReview();
        return party;
    }

    private static ApiException NotInReview() => ApiException.Conflict("This party is not waiting for review.", "party_not_in_review");

    private Task<string?> VenueNameAsync(Guid? venueId, CancellationToken ct) => venueId is { } v
        ? db.VenueProfiles.Where(x => x.Id == v).Select(x => (string?)x.VenueName).FirstOrDefaultAsync(ct)
        : Task.FromResult<string?>(null);

    private async Task PushAsync(Guid userId, string type, string title, string body, object data)
    {
        try
        {
            await notifier.SendAsync(new Push([userId], type, title, body, data), CancellationToken.None);
        }
        catch (Exception e)
        {
            logger.LogWarning(e, "Could not push {Type} to {UserId}", type, userId);
        }
    }
}
