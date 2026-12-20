using FindMyParty.Api.Bookings;
using FindMyParty.Api.Cities;
using FindMyParty.Api.Common;
using FindMyParty.Api.Data;
using FindMyParty.Api.Parties;
using Microsoft.EntityFrameworkCore;

namespace FindMyParty.Api.Demo.Seeds;

/// <summary>
/// The holiday season in the demo city: named parties at the seven venues from the second half of December to
/// New Year's Day, with New Year's Eve at every venue. Each has a line-up and, as the night gets close, passes taken
/// by demo guests, so the beams show an expected crowd. Made once each, for this season only; a party already made,
/// or one whose night has passed, is left alone.
/// </summary>
public class HolidayDemoSeed(AppDbContext db, TimeProvider time) : IDemoSeed
{
    public int Order => 15; // after the venues' looks and line-ups (10), before Glow (30)

    private record Act(string Name, string Role, double Hours);

    /// <summary>A holiday party: the day it starts (December; January for "Jan"), local start and length, and the rest.</summary>
    private record Night(string Slug, int Month, int Day, int StartHour, int Hours, string Title, string Genre, decimal Price,
        int Capacity, int PassesTaken, int? AgeLimit, string Description, params Act[] Acts);

    private static readonly Night[] Season =
    [
        new("monkey", 12, 19, 23, 5, "Winter Warm-Up", "Techno", 8, 300, 140, 18, "The first cold night of the season. Doors at 23:00.",
            new Act("Lena K", "DJ", 0), new Act("DJ Proximus", "DJ", 2)),
        new("kula", 12, 19, 22, 6, "Snow Globe Rooftop", "House", 10, 220, 110, 18, "Heaters on, the city lights below.",
            new Act("Sunset Selectors", "DJ", 0), new Act("Lena K", "DJ", 3)),
        new("hangar-7", 12, 20, 23, 7, "Frozen Warehouse", "Techno", 10, 400, 160, 18, "Seven hours, one room.",
            new Act("Kontra", "DJ", 0), new Act("Nox", "DJ", 3)),
        new("dr-house", 12, 20, 22, 5, "Deep December", "House", 6, 200, 70, null, "Records only.",
            new Act("VRT", "DJ", 0), new Act("Deep Room", "DJ", 2.5)),
        new("atlas", 12, 24, 22, 5, "Christmas Eve Party", "Pop", 5, 180, 60, null, "Christmas songs until midnight, then the hits.",
            new Act("DJ Mila", "DJ", 0)),
        new("neon-basta", 12, 24, 20, 4, "Candlelight Live", "Live", 0, 120, 50, null, "An acoustic Christmas Eve in the garden.",
            new Act("Ana & Band", "Band", 0)),
        new("blok-5", 12, 25, 22, 5, "Christmas Night Bass", "Balkan", 5, 250, 90, null, "For everyone who is done with family dinner.",
            new Act("Trio Morača", "Band", 0), new Act("DJ Ćale", "DJ", 2)),
        new("monkey", 12, 26, 23, 5, "Boxing Day Bounce", "Techno", 8, 300, 120, 18, "Back to it.",
            new Act("DJ Proximus", "DJ", 0), new Act("Lena K", "DJ", 2.5)),
        new("kula", 12, 27, 22, 6, "Last Rooftop of the Year", "House", 12, 220, 130, 18, "The last Saturday of the year, above the city.",
            new Act("Lena K", "DJ", 0), new Act("Sunset Selectors", "DJ", 3)),
        new("dr-house", 12, 30, 22, 5, "NYE Warm-Up", "House", 5, 200, 60, null, "The night before the night.",
            new Act("Deep Room", "DJ", 0)),

        // New Year's Eve: every venue.
        new("monkey", 12, 31, 22, 8, "NYE: Countdown", "Techno", 25, 300, 240, 18, "Countdown at midnight, then until the sun comes up.",
            new Act("Lena K", "DJ", 0), new Act("DJ Proximus", "DJ", 2), new Act("Kontra", "DJ", 5)),
        new("kula", 12, 31, 21, 8, "NYE Rooftop Fireworks", "House", 30, 220, 200, 18, "The best view of the fireworks in the city.",
            new Act("Sunset Selectors", "DJ", 0), new Act("Lena K", "DJ", 3), new Act("VRT", "DJ", 5.5)),
        new("dr-house", 12, 31, 22, 7, "NYE Vinyl Night", "House", 15, 200, 150, null, "Midnight on a record.",
            new Act("VRT", "DJ", 0), new Act("Deep Room", "DJ", 3)),
        new("blok-5", 12, 31, 21, 8, "NYE Balkan Bash", "Balkan", 15, 250, 210, null, "Trubači at midnight.",
            new Act("Trio Morača", "Band", 0), new Act("Trubači Orkestar", "Band", 2.5), new Act("DJ Ćale", "DJ", 5)),
        new("neon-basta", 12, 31, 21, 6, "NYE Garden Live", "Live", 20, 120, 100, null, "A band, a fire pit and the countdown outside.",
            new Act("Ana & Band", "Band", 0)),
        new("hangar-7", 12, 31, 23, 11, "NYE Warehouse 11", "Techno", 20, 400, 300, 18, "Eleven hours into the new year.",
            new Act("Kontra", "DJ", 0), new Act("Nox", "DJ", 3), new Act("Raw Cuts Crew", "DJ", 7)),
        new("atlas", 12, 31, 22, 7, "NYE Glitter Ball", "Pop", 15, 180, 150, null, "Dress up. Glitter at midnight.",
            new Act("DJ Mila", "DJ", 0)),

        new("kula", 1, 1, 16, 7, "New Year's Day Recovery", "House", 5, 220, 60, null, "Slow sunset sounds for the first day of the year.",
            new Act("Sunset Selectors", "DJ", 0)),
    ];

    /// <summary>Holiday parties appear at most this long before they start (from early November).</summary>
    private static readonly TimeSpan MadeAhead = TimeSpan.FromDays(60);

    /// <summary>Demo guests with no part in the friends' story (the first six are the named friends).</summary>
    private const int NamedGuests = 6;

    public async Task SeedAsync(DemoContext demo, CancellationToken ct)
    {
        var now = time.GetUtcNow().UtcDateTime;
        // The season the demo is in: December of this year, or of last year during early January.
        var local = CityClock.Local(now, City.Default);
        var year = local.Month == 1 && local.Day <= 6 ? local.Year - 1 : local.Year;
        var bookers = demo.Guests.Skip(NamedGuests).ToList();

        foreach (var night in Season)
        {
            if (!demo.Has(night.Slug)) continue;
            var startLocal = new DateTime(night.Month == 1 ? year + 1 : year, night.Month, night.Day, night.StartHour, 0, 0, DateTimeKind.Unspecified);
            var start = CityClock.Utc(startLocal, City.Default);
            var end = start.AddHours(night.Hours);
            if (end <= now || start - now > MadeAhead) continue;

            var id = demo.IdFor($"holiday:{year}:{night.Slug}:{night.Month:00}-{night.Day:00}:{night.Title}");
            if (await db.Parties.AnyAsync(p => p.Id == id, ct)) continue;

            var venue = await db.VenueProfiles.AsNoTracking().FirstAsync(v => v.Id == demo.VenueId(night.Slug), ct);
            var title = night.Title.StartsWith("NYE") && night.Title.Contains("Countdown") ? $"{night.Title} {year + 1}" : night.Title;
            var party = new Party(id, demo.HostId(night.Slug), venue.Id, new PartyRequest
            {
                Title = title, Description = night.Description, Price = night.Price, Capacity = night.Capacity,
                StartsAt = start, EndsAt = end, Latitude = venue.Latitude, Longitude = venue.Longitude, Genre = night.Genre,
                AgeLimit = night.AgeLimit,
            });
            party.SetHeadliner(night.Acts[0].Name, night.Acts[0].Role);
            party.PublishNow();
            db.Parties.Add(party);

            var order = 0;
            foreach (var act in night.Acts)
                db.Set<PartyAct>().Add(new PartyAct { Id = Guid.NewGuid(), PartyId = id, Name = act.Name, Role = act.Role, StartsAt = start.AddHours(act.Hours), Order = order++ });

            // Passes taken but nobody scanned yet: the venue's beam shows "expected" for that night.
            var passes = Math.Min(night.PassesTaken, night.Capacity);
            var left = passes;
            var n = 0;
            while (left > 0 && bookers.Count > 0)
            {
                var size = Math.Min(left, 2 + n % 4);
                var guest = bookers[n % bookers.Count];
                db.Bookings.Add(new Booking(guest.Id, id, size, night.Price, $"holiday-{id:N}-{n}", end, heldUntil: end, createdAt: now));
                left -= size;
                n++;
            }
            db.Entry(party).Property(p => p.TicketsSold).CurrentValue = passes - left;

            await db.SaveChangesAsync(ct);
            db.ChangeTracker.Clear();
        }
    }
}
