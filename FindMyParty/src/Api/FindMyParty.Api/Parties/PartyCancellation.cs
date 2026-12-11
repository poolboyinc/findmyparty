using FindMyParty.Api.Bookings;
using FindMyParty.Api.Common;
using FindMyParty.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace FindMyParty.Api.Parties;

/// <summary>
/// Cancelling a party: by its host, or by the platform admin taking content down. Only a draft or published party that
/// has not ended. Bookings with nobody inside are cancelled and their spots and guest passes go back; a booking whose
/// guests are already inside is left alone. Bookers and guest-pass holders hear about it ("party_cancelled").
/// </summary>
public class PartyCancellation(AppDbContext db, INotifier notifier, TimeProvider time, ILogger<PartyCancellation> logger)
{
    public async Task CancelAsync(Party party, CancellationToken ct = default)
    {
        var now = time.GetUtcNow().UtcDateTime;
        if (party.Status is not (PartyStatus.Draft or PartyStatus.Published))
            throw ApiException.Conflict("This party was cancelled.", "party_cancelled");
        if (party.EndsAt <= now) throw ApiException.Conflict("This party is over.", "party_over");

        // The party, its bookings, its guest passes and its held spots change together or not at all.
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        party.Cancel();
        await db.SaveChangesAsync(ct);

        var open = await db.Bookings
            .Where(b => b.PartyId == party.Id && (b.Status == BookingStatus.Pending || b.Status == BookingStatus.Confirmed))
            .Select(b => new { b.Id, b.UserId, b.TicketCount, b.CheckedInCount })
            .ToListAsync(ct);
        var cancelled = open.Where(b => b.CheckedInCount == 0).ToList();
        var cancelledIds = cancelled.Select(b => b.Id).ToList();
        var openIds = open.Select(b => b.Id).ToList();

        // Everyone holding a pass who is not inside yet: the bookers whose booking goes, and guest-pass holders on any booking.
        var holders = await db.Set<GuestPass>()
            .Where(g => openIds.Contains(g.BookingId) && g.ClaimedByUserId != null && g.RevokedAt == null && g.CheckedInAt == null)
            .Select(g => g.ClaimedByUserId!.Value)
            .ToListAsync(ct);

        if (cancelledIds.Count > 0)
        {
            await db.Bookings.Where(b => cancelledIds.Contains(b.Id))
                .ExecuteUpdateAsync(s => s.SetProperty(b => b.Status, BookingStatus.Cancelled), ct);
            await db.Set<GuestPass>().Where(g => cancelledIds.Contains(g.BookingId) && g.RevokedAt == null && g.CheckedInAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(g => g.RevokedAt, now), ct);
            await BookingService.ReleaseAsync(db, party.Id, cancelled.Sum(b => b.TicketCount), ct);
        }
        await tx.CommitAsync(ct);

        var told = cancelled.Select(b => b.UserId).Concat(holders).Distinct().ToList();
        if (told.Count == 0) return;
        try
        {
            var venue = party.VenueId is { } venueId
                ? await db.VenueProfiles.AsNoTracking().Where(v => v.Id == venueId).Select(v => new { v.VenueName, v.CitySlug }).FirstOrDefaultAsync(ct)
                : null;
            var where = venue?.VenueName ?? party.Title;
            await notifier.SendAsync(new Push(told, "party_cancelled", $"{where}: {party.Title} is cancelled",
                $"{Money.When(party.StartsAt, venue?.CitySlug)}. Your pass no longer holds a spot.",
                new { partyId = party.Id }), CancellationToken.None);
        }
        catch (Exception e)
        {
            logger.LogWarning(e, "Could not tell the guests of party {PartyId} that it was cancelled", party.Id);
        }
    }
}
