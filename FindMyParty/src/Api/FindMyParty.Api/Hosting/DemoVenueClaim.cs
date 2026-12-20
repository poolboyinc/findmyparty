using FindMyParty.Api.Bookings;
using FindMyParty.Api.Data;
using FindMyParty.Api.Demo;
using FindMyParty.Api.Door;
using FindMyParty.Api.Glow;
using FindMyParty.Api.Identity;
using FindMyParty.Api.Parties;
using FindMyParty.Api.Signs;
using Microsoft.EntityFrameworkCore;

namespace FindMyParty.Api.Hosting;

/// <summary>
/// Handing a demo venue to a real one (approving a host application with claimVenueId). The venue row itself moves to the
/// applicant, so its building, footprint and beam stay; what the demo put on it goes first:
/// - parties that have not ended are taken down: one with real people holding passes is cancelled through
///   PartyCancellation (they get "party_cancelled"), then each is deleted; every demo party (past ones too) is unhooked
///   from the venue, so demo scans never show as the real venue's history or crowd;
/// - demo signs booked for the venue are cancelled (the wall itself, a SignSpot, stays the venue's);
/// - perk switches are removed and sponsored perks there switched off: the new host decides those;
/// - the demo door logins of the venue are deleted.
/// The seeder never touches the venue again (DemoSeeder.ReleasedVenueIdsAsync).
/// </summary>
public class DemoVenueClaim(AppDbContext db, PartyCancellation cancellation, TimeProvider time, ILogger<DemoVenueClaim> logger)
{
    private static readonly string DemoSuffix = "@" + DemoSeeder.EmailDomain.ToUpperInvariant();

    /// <summary>Venues run by a demo account (an address at @findmyparty.demo).</summary>
    public IQueryable<VenueProfile> DemoVenues() =>
        db.VenueProfiles.Where(v => db.Users.Any(u => u.Id == v.UserId && u.NormalizedEmail!.EndsWith(DemoSuffix)));

    public async Task ClearAsync(Guid venueId, CancellationToken ct)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var parties = await db.Parties.Where(p => p.VenueId == venueId && !p.IsDeleted && p.EndsAt > now).ToListAsync(ct);
        foreach (var party in parties)
        {
            if (Party.CanCancel(party.Status) && await RealPeopleHoldPassesAsync(party.Id, ct))
            {
                await cancellation.CancelAsync(party, ct);
                logger.LogInformation("Demo party {PartyId} cancelled for a venue hand-over: real guests held passes", party.Id);
            }
            party.Delete();
        }
        await db.SaveChangesAsync(ct);

        await db.Parties.Where(p => p.VenueId == venueId).ExecuteUpdateAsync(s => s.SetProperty(p => p.VenueId, (Guid?)null), ct);
        await db.Set<SignBooking>()
            .Where(b => b.VenueId == venueId && (b.Status == SignBooking.PendingReview || b.Status == SignBooking.Approved))
            .ExecuteUpdateAsync(s => s.SetProperty(b => b.Status, SignBooking.Cancelled), ct);
        await db.Set<VenuePerk>().Where(p => p.VenueId == venueId).ExecuteDeleteAsync(ct);
        await db.Set<SponsoredPerk>().Where(p => p.VenueId == venueId && p.Active).ExecuteUpdateAsync(s => s.SetProperty(p => p.Active, false), ct);

        var doorUsers = await db.Set<DoorStaff>().Where(s => s.VenueId == venueId).Select(s => s.UserId).ToListAsync(ct);
        await db.Set<DoorStaff>().Where(s => s.VenueId == venueId).ExecuteDeleteAsync(ct);
        if (doorUsers.Count > 0) await db.Users.Where(u => doorUsers.Contains(u.Id)).ExecuteDeleteAsync(ct);
    }

    /// <summary>Someone other than a demo account holds an open booking on the party, or a guest pass on one.</summary>
    private async Task<bool> RealPeopleHoldPassesAsync(Guid partyId, CancellationToken ct)
    {
        var open = db.Bookings.Where(b => b.PartyId == partyId && (b.Status == BookingStatus.Pending || b.Status == BookingStatus.Confirmed));
        var people = await open.Select(b => b.UserId)
            .Concat(db.Set<GuestPass>().Where(g => open.Any(b => b.Id == g.BookingId) && g.ClaimedByUserId != null && g.RevokedAt == null)
                .Select(g => g.ClaimedByUserId!.Value))
            .Distinct().ToListAsync(ct);
        if (people.Count == 0) return false;
        var keys = people.Select(id => id.ToString()).ToList();
        return await db.Users.AnyAsync(u => keys.Contains(u.Id) && !u.NormalizedEmail!.EndsWith(DemoSuffix), ct);
    }
}
