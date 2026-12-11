using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FindMyParty.Api.Bookings;
using FindMyParty.Api.Common;
using FindMyParty.Api.Demo;
using FindMyParty.Api.Glow;
using FindMyParty.Api.Identity;
using FindMyParty.Api.Parties;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;
using Xunit;

namespace FindMyParty.Api.Tests;

/// <summary>Bookings, parties, uploads, Glow and leaving: the fixes from the pre-launch audit.</summary>
[Collection("api")]
public class LaunchFixTests(TestApp app)
{
    private static DateTime In(int hours) => DateTime.UtcNow.AddHours(hours);

    /// <summary>Lets `guests` of the booking in, straight in the database (as a scan would).</summary>
    private Task AdmitOnAsync(Guid bookingId, int guests) => app.WithDb(async db =>
    {
        var booking = await db.Bookings.SingleAsync(b => b.Id == bookingId);
        db.Entry(booking).Property(b => b.CheckedInCount).CurrentValue = guests;
        db.Entry(booking).Property(b => b.Status).CurrentValue = BookingStatus.Confirmed;
        db.CheckIns.Add(new CheckIn { Id = Guid.NewGuid(), BookingId = booking.Id, PartyId = booking.PartyId, Admitted = guests, At = DateTime.UtcNow,
            ByUserId = Guid.NewGuid(), GuestUserId = booking.UserId, AmountDue = 10 });
        return await db.SaveChangesAsync();
    });

    // ── six spots per party ──

    [Fact]
    public async Task One_account_holds_at_most_six_spots_on_a_party_across_bookings()
    {
        var party = await app.PublishedPartyAsync(await app.HostAsync(), capacity: 50);
        var guest = await app.UserAsync();
        await guest.BookedAsync(party, tickets: 4);

        var tooMany = await guest.BookAsync(party, tickets: 3);
        var quote = await guest.Http.GetAsync($"/api/bookings/quote?partyId={party}&ticketCount=3");
        var fits = await guest.BookAsync(party, tickets: 2);

        Assert.Equal((HttpStatusCode.Conflict, "ticket_limit"), (tooMany.StatusCode, (await tooMany.ProblemAsync()).Code));
        Assert.Equal((HttpStatusCode.Conflict, "ticket_limit"), (quote.StatusCode, (await quote.ProblemAsync()).Code));
        Assert.Equal(HttpStatusCode.OK, fits.StatusCode);
        Assert.Equal(6, await app.TicketsSoldAsync(party));
    }

    [Fact]
    public async Task Bookings_sent_at_once_cannot_slip_past_the_six_spot_limit()
    {
        var party = await app.PublishedPartyAsync(await app.HostAsync(), capacity: 100);
        var guest = await app.UserAsync();

        var all = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => guest.BookAsync(party, tickets: 4)));

        Assert.Single(all, r => r.IsSuccessStatusCode);
        Assert.Equal(4, await app.TicketsSoldAsync(party));
    }

    [Fact]
    public async Task A_cancelled_booking_frees_its_spots_for_the_limit()
    {
        var party = await app.PublishedPartyAsync(await app.HostAsync(), capacity: 50);
        var guest = await app.UserAsync();
        var first = await guest.BookedAsync(party, tickets: 6);
        (await guest.Http.DeleteAsync($"/api/bookings/{first}")).EnsureSuccessStatusCode();

        Assert.True((await guest.BookAsync(party, tickets: 6)).IsSuccessStatusCode);
    }

    // ── cancelling a party ──

    [Fact]
    public async Task Cancelling_a_party_leaves_guests_already_inside_alone_and_tells_the_others()
    {
        var host = await app.HostAsync();
        var party = await app.PublishedPartyAsync(host, capacity: 50);
        var (waiting, inside) = (await app.UserAsync(), await app.UserAsync());
        var waitingBooking = await waiting.BookedAsync(party, tickets: 2);
        var insideBooking = await inside.BookedAsync(party, tickets: 3);
        await AdmitOnAsync(insideBooking, 3);

        var response = await host.Http.PostAsync($"/api/parties/{party}/cancel", null);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var statuses = await app.WithDb(db => db.Bookings.Where(b => b.PartyId == party).ToDictionaryAsync(b => b.Id, b => b.Status));
        Assert.Equal(BookingStatus.Cancelled, statuses[waitingBooking]);
        Assert.Equal(BookingStatus.Confirmed, statuses[insideBooking]);
        Assert.Equal(3, await app.TicketsSoldAsync(party));
        var push = Assert.Single(app.Notifier.SentTo(waiting.Id, "party_cancelled"));
        Assert.Contains(party.ToString(), JsonSerializer.Serialize(push.Data));
        Assert.Empty(app.Notifier.SentTo(inside.Id, "party_cancelled"));
    }

    [Fact]
    public async Task Only_a_draft_or_published_party_that_has_not_ended_can_be_cancelled()
    {
        var at = await app.HostAloneAsync();
        var ended = await app.PartyAtAsync(at, In(-8), In(-2));
        var party = await app.PublishedPartyAsync(at.Host);
        (await at.Host.Http.PostAsync($"/api/parties/{party}/cancel", null)).EnsureSuccessStatusCode();

        var again = await at.Host.Http.PostAsync($"/api/parties/{party}/cancel", null);
        var over = await at.Host.Http.PostAsync($"/api/parties/{ended}/cancel", null);

        Assert.Equal((HttpStatusCode.Conflict, "party_cancelled"), (again.StatusCode, (await again.ProblemAsync()).Code));
        Assert.Equal((HttpStatusCode.Conflict, "party_over"), (over.StatusCode, (await over.ProblemAsync()).Code));
    }

    // ── party times ──

    [Fact]
    public async Task Party_times_with_an_offset_or_without_a_zone_are_stored_as_utc()
    {
        var at = await app.HostAloneAsync();
        var start = DateTime.UtcNow.Date.AddDays(3).AddHours(21);
        object Body(string startsAt, string endsAt) => new
        {
            title = "Offsets", description = "", price = 5, capacity = 10, startsAt, endsAt, latitude = at.Latitude, longitude = at.Longitude,
        };

        var withOffset = await at.Host.Http.PostAsJsonAsync("/api/parties",
            Body(start.AddHours(1).ToString("yyyy-MM-ddTHH:mm:ss") + "+01:00", start.AddHours(6).ToString("yyyy-MM-ddTHH:mm:ss") + "+01:00"));
        var withoutZone = await at.Host.Http.PostAsJsonAsync("/api/parties",
            Body(start.ToString("yyyy-MM-ddTHH:mm:ss"), start.AddHours(5).ToString("yyyy-MM-ddTHH:mm:ss")));

        Assert.Equal(HttpStatusCode.Created, withOffset.StatusCode);
        Assert.Equal(HttpStatusCode.Created, withoutZone.StatusCode);
        foreach (var created in new[] { withOffset, withoutZone })
        {
            var id = (await created.Content.ReadFromJsonAsync<TestApp.IdBody>())!.Id;
            Assert.Equal(start, await app.WithDb(db => db.Parties.Where(p => p.Id == id).Select(p => p.StartsAt).SingleAsync()));
        }
    }

    [Fact]
    public async Task The_date_filter_follows_the_citys_night_not_the_utc_day()
    {
        var at = await app.HostAloneAsync();
        var night = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(5));
        // 01:30 Podgorica time on the next morning is still that night; a party ending at 07:00 the next morning is not the next night's.
        var lateOne = await app.PartyAtAsync(at, CityClock.Utc(night.AddDays(1).ToDateTime(new TimeOnly(1, 30)), "podgorica"),
            CityClock.Utc(night.AddDays(1).ToDateTime(new TimeOnly(5, 0)), "podgorica"), title: "Late");
        var overnight = await app.PartyAtAsync(at, CityClock.Utc(night.ToDateTime(new TimeOnly(23, 0)), "podgorica"),
            CityClock.Utc(night.AddDays(1).ToDateTime(new TimeOnly(7, 0)), "podgorica"), title: "Overnight");

        async Task<List<Guid>> On(DateOnly date) =>
            (await app.CreateClient().GetFromJsonAsync<List<PartyResponse>>($"/api/parties?city=podgorica&date={date:yyyy-MM-dd}&{at.Near}"))!.Select(p => p.Id).ToList();

        var thatNight = await On(night);
        var nextNight = await On(night.AddDays(1));
        Assert.Contains(lateOne, thatNight);
        Assert.Contains(overnight, thatNight);
        Assert.DoesNotContain(lateOne, nextNight);
        Assert.DoesNotContain(overnight, nextNight);
    }

    // ── uploads ──

    private static MultipartFormDataContent Upload(byte[] bytes)
    {
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        return new MultipartFormDataContent { { file, "file", "upload.jpg" } };
    }

    [Fact]
    public async Task An_uploaded_photo_is_stored_without_its_exif()
    {
        var host = await app.HostAsync();
        var party = await app.DraftPartyAsync(host);
        var photo = TestImages.JpegWithExif();
        Assert.True(photo.AsSpan().IndexOf("Exif"u8) > 0);

        var response = await host.Http.PostAsync($"/api/parties/{party}/image", Upload(photo));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var key = app.Images.Uploads.Last(u => u.Key.StartsWith($"parties/{party}/")).Key;
        var stored = app.Images.Stored[key];
        Assert.Equal(-1, stored.AsSpan().IndexOf("Exif"u8));
        Assert.Equal(-1, stored.AsSpan().IndexOf("GPS"u8));
        using var decoded = SKBitmap.Decode(stored);
        Assert.Equal((4, 4), (decoded.Width, decoded.Height));
    }

    [Fact]
    public async Task A_picture_larger_than_4096_pixels_is_scaled_down()
    {
        var host = await app.HostAsync();
        var party = await app.DraftPartyAsync(host);

        (await host.Http.PostAsync($"/api/parties/{party}/image", Upload(TestImages.Png(5000, 20)))).EnsureSuccessStatusCode();

        using var decoded = SKBitmap.Decode(app.Images.Stored[app.Images.Uploads.Last(u => u.Key.StartsWith($"parties/{party}/")).Key]);
        Assert.Equal(4096, decoded.Width);
    }

    [Fact]
    public async Task An_upload_without_a_file_or_with_a_broken_one_is_a_400()
    {
        var host = await app.HostAsync();
        var party = await app.DraftPartyAsync(host);
        var truncated = TestImages.Png(40, 40)[..30];

        var empty = await host.Http.PostAsync($"/api/parties/{party}/image", new MultipartFormDataContent { { new StringContent("x"), "other" } });
        var notMultipart = await host.Http.PostAsync($"/api/parties/{party}/image", null);
        var broken = await host.Http.PostAsync($"/api/parties/{party}/image", Upload(truncated));
        var artwork = await host.Http.PostAsync("/api/hosts/signs/artwork", new MultipartFormDataContent());

        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, notMultipart.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, broken.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, artwork.StatusCode);
    }

    [Fact]
    public async Task A_party_image_cannot_be_set_to_an_outside_address()
    {
        var host = await app.HostAsync();
        var body = new { title = "Neon", description = "", price = 5, capacity = 10, startsAt = In(4), endsAt = In(9), latitude = 42.44, longitude = 19.26,
            imageUrl = "https://evil.example/tracker.png" };

        var created = await host.Http.PostAsJsonAsync("/api/parties", body);
        var id = (await created.Content.ReadFromJsonAsync<TestApp.IdBody>())!.Id;

        Assert.Null(await app.WithDb(db => db.Parties.Where(p => p.Id == id).Select(p => p.ImageUrl).SingleAsync()));
    }

    [Fact]
    public async Task Sign_artwork_must_be_the_hosts_own_upload()
    {
        var (host, _) = await app.HostInAsync();
        var (other, _) = await app.HostInAsync();
        var spot = await (await app.AdminAsync()).SpotAsync();
        var form = new MultipartFormDataContent { { new ByteArrayContent(TestImages.Png()), "file", "sign.png" } };
        var own = (await (await host.Http.PostAsync("/api/hosts/signs/artwork", form)).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("artworkUrl").GetString();
        object Sign(string? artworkUrl) => new
        {
            format = "facade", spotId = spot.Id, text = "NEON|FRIDAY", colorTop = "#ec5b93", colorBottom = "#7b2ff7", ink = "#ffffff", artworkUrl
        };

        var outside = await host.BookSignAsync(Sign("https://evil.example/a.png"));
        var someoneElses = await other.BookSignAsync(Sign(own));
        var mine = await host.BookSignAsync(Sign(own));

        Assert.Equal(HttpStatusCode.BadRequest, outside.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, someoneElses.StatusCode);
        Assert.Equal(HttpStatusCode.OK, mine.StatusCode);
    }

    // ── Glow ──

    [Fact]
    public async Task Scanning_yourself_in_earns_no_glow()
    {
        var venue = await app.VenueAsync();
        var at = DateTime.UtcNow.AddMinutes(-30);
        var party = await app.PartyAsync(venue, at.AddHours(-1), at.AddHours(4));

        var award = await app.TellAsync(new CheckInEvent(Guid.NewGuid(), Guid.NewGuid(), party, venue.Id, venue.Host.Id, 1, at, true, venue.Host.Id));

        Assert.Null(award);
        Assert.Equal(0, await app.WithDb(db => db.Set<GlowEntry>().CountAsync(x => x.UserId == venue.Host.Id)));
    }

    [Fact]
    public async Task Two_first_scans_at_once_pay_the_inviter_once()
    {
        var (inviter, guest) = (await app.PersonAsync(), await app.PersonAsync());
        await app.EditUserAsync(guest.Id, u => u.ReferredByUserId = inviter.Id.ToString());
        var (one, two) = (await app.VenueAsync(), await app.VenueAsync());
        var at = DateTime.UtcNow.AddMinutes(-30);
        var events = new List<CheckInEvent>();
        foreach (var venue in new[] { one, two })
        {
            var party = await app.PartyAsync(venue, at.AddHours(-1), at.AddHours(4));
            events.Add(new CheckInEvent(Guid.NewGuid(), Guid.NewGuid(), party, venue.Id, guest.Id, 1, at, true, venue.Host.Id));
        }

        await Task.WhenAll(events.Select(async e =>
        {
            using var scope = app.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<GlowService>().AwardAsync(e, push: false, CancellationToken.None);
        }));

        Assert.Equal(1, await app.WithDb(db => db.Set<GlowEntry>().CountAsync(x => x.UserId == inviter.Id && x.Kind == GlowKinds.Referral)));
    }

    // ── leaving ──

    [Fact]
    public async Task Deleting_an_account_gives_back_only_unused_spots_and_keeps_door_totals_without_the_person()
    {
        var party = await app.PublishedPartyAsync(await app.HostAsync(), capacity: 20);
        var guest = await app.UserAsync();
        var booking = await guest.BookedAsync(party, tickets: 4);
        await AdmitOnAsync(booking, 2);

        (await guest.Http.DeleteAsync("/api/auth/account")).EnsureSuccessStatusCode();

        Assert.Equal(2, await app.TicketsSoldAsync(party)); // the two inside are still inside
        var scans = await app.WithDb(db => db.CheckIns.Where(c => c.BookingId == booking).ToListAsync());
        var scan = Assert.Single(scans);
        Assert.Equal((Guid.Empty, 10m), (scan.GuestUserId, scan.AmountDue));
    }
}
