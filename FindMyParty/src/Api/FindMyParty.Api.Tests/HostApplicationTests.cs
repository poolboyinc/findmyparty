using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FindMyParty.Api.Bookings;
using FindMyParty.Api.Common;
using FindMyParty.Api.Data;
using FindMyParty.Api.Demo;
using FindMyParty.Api.Door;
using FindMyParty.Api.Glow;
using FindMyParty.Api.Hosting;
using FindMyParty.Api.Identity;
using FindMyParty.Api.Parties;
using FindMyParty.Api.Signs;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FindMyParty.Api.Tests;

/// <summary>"Host on FindMyParty": applying, the admin's review, claiming a demo venue, and finding a user to onboard.</summary>
[Collection("api")]
public class HostApplicationTests(TestApp app)
{
    private static object Body(double lat, double lng, string venueName = "Club Orbit", string role = "owner", string phone = "+382 67 123 456",
        string? instagram = "@club.orbit", string? address = "Bulevar 1", int? capacity = 400, string? note = "We do techno.") => new
    {
        venueName, latitude = lat, longitude = lng, address, role, phone, instagram, nights = "Fri, Sat", capacity, note,
    };

    private static async Task<HostApplicationDto> AppliedAsync(Actor user, double lat, double lng, string venueName = "Club Orbit")
    {
        var response = await user.Http.PostAsJsonAsync("/api/host-applications", Body(lat, lng, venueName));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<HostApplicationDto>())!;
    }

    private static async Task<List<AdminHostApplicationDto>> ListAsync(Actor admin, string status = "pending") =>
        (await admin.Http.GetFromJsonAsync<List<AdminHostApplicationDto>>($"/api/admin/host-applications?status={status}"))!;

    private static JsonElement Data(Push push) => JsonSerializer.SerializeToElement(push.Data, new JsonSerializerOptions(JsonSerializerDefaults.Web));

    /// <summary>A demo host (an address at @findmyparty.demo) that can sign in, with a venue on this spot.</summary>
    private async Task<(Actor Host, Guid Venue)> DemoHostAsync(double lat, double lng, string name = "Demo Club")
    {
        var actor = await app.UserAsync($"demo-{Guid.NewGuid():N}@{DemoSeeder.EmailDomain}");
        var venueId = Guid.NewGuid();
        using (var scope = app.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            await users.AddToRoleAsync((await users.FindByIdAsync(actor.Id.ToString()))!, Roles.Host);
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.VenueProfiles.Add(new VenueProfile
            {
                Id = venueId, UserId = actor.Id.ToString(), VenueName = name, Address = "Demo street 1", Latitude = lat, Longitude = lng,
                Footprint = "[[19.26,42.44],[19.27,42.44],[19.26,42.44]]", BuildingHeightM = 18, Kind = "Club",
            });
            await db.SaveChangesAsync();
        }
        return (await app.LoginAsync(actor.Email), venueId);
    }

    // ── applying ──

    [Fact]
    public async Task Applying_files_an_application_in_the_nearest_city_and_tells_the_admins()
    {
        var admin = await app.AdminAsync();
        var user = await app.UserAsync();

        var application = await AppliedAsync(user, 42.4411, 19.2594);

        Assert.Equal(("pending", "Club Orbit", "podgorica", "owner", "club.orbit"),
            (application.Status, application.VenueName, application.CitySlug, application.Role, application.Instagram));
        Assert.Equal(("+382 67 123 456", "Fri, Sat", 400, "We do techno.", "Bulevar 1"),
            (application.Phone, application.Nights, application.Capacity, application.Note, application.Address));
        Assert.Null(application.ReviewedAt);
        Assert.Null(application.RejectReason);
        var push = Assert.Single(app.Notifier.SentTo(admin.Id, HostApplicationService.FiledPush).Where(p => Data(p).GetProperty("applicationId").GetGuid() == application.Id));
        Assert.Contains("Club Orbit", push.Body);
        Assert.Empty(app.Notifier.SentTo(user.Id, HostApplicationService.FiledPush));
    }

    [Fact]
    public async Task Mine_is_empty_before_applying_and_then_the_latest_application()
    {
        var user = await app.UserAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await user.Http.GetAsync("/api/host-applications/mine")).StatusCode);

        var application = await AppliedAsync(user, 42.44, 19.26);

        var mine = await user.Http.GetFromJsonAsync<HostApplicationDto>("/api/host-applications/mine");
        Assert.Equal((application.Id, "pending"), (mine!.Id, mine.Status));
        var raw = await user.Http.GetFromJsonAsync<JsonElement>("/api/host-applications/mine");
        foreach (var field in new[] { "id", "status", "venueName", "latitude", "longitude", "address", "citySlug", "role", "phone", "instagram",
                     "nights", "capacity", "note", "rejectReason", "createdAt", "reviewedAt" })
            Assert.True(raw.TryGetProperty(field, out _), field);
    }

    [Fact]
    public async Task One_application_waits_at_a_time_and_a_host_cannot_apply()
    {
        var user = await app.UserAsync();
        await AppliedAsync(user, 42.44, 19.26);
        var again = await user.Http.PostAsJsonAsync("/api/host-applications", Body(42.44, 19.26));
        Assert.Equal((HttpStatusCode.Conflict, "application_pending"), (again.StatusCode, (await again.ProblemAsync()).Code));

        var host = await app.HostAsync();
        var asHost = await host.Http.PostAsJsonAsync("/api/host-applications", Body(42.44, 19.26));
        Assert.Equal((HttpStatusCode.Conflict, "already_host"), (asHost.StatusCode, (await asHost.ProblemAsync()).Code));
    }

    [Theory]
    [InlineData("A", "owner", "+382 67 123 456", 100, "venueName")]
    [InlineData("Club Orbit", "dj", "+382 67 123 456", 100, "role")]
    [InlineData("Club Orbit", "owner", "call me", 100, "phone")]
    [InlineData("Club Orbit", "owner", "12345", 100, "phone")]
    [InlineData("Club Orbit", "owner", "+382 67 123 456", 0, "capacity")]
    [InlineData("Club Orbit", "owner", "+382 67 123 456", 20001, "capacity")]
    public async Task A_wrong_field_is_named(string venueName, string role, string phone, int capacity, string field)
    {
        var user = await app.UserAsync();
        var response = await user.Http.PostAsJsonAsync("/api/host-applications", Body(42.44, 19.26, venueName, role, phone, capacity: capacity));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(("invalid", field), (problem.GetProperty("code").GetString(), problem.GetProperty("field").GetString()));
    }

    [Fact]
    public async Task Long_texts_and_a_missing_pin_are_refused_and_a_rude_venue_name_is_not_allowed()
    {
        var user = await app.UserAsync();
        var noPin = await user.Http.PostAsJsonAsync("/api/host-applications", new { venueName = "Club Orbit", role = "owner", phone = "+382 67 123 456" });
        Assert.Equal(HttpStatusCode.BadRequest, noPin.StatusCode);
        var longNote = await user.Http.PostAsJsonAsync("/api/host-applications", Body(42.44, 19.26, note: new string('x', 501)));
        Assert.Equal(HttpStatusCode.BadRequest, longNote.StatusCode);
        var rude = await user.Http.PostAsJsonAsync("/api/host-applications", Body(42.44, 19.26, venueName: "Fuck Club"));
        Assert.Equal((HttpStatusCode.BadRequest, "name_not_allowed"), (rude.StatusCode, (await rude.ProblemAsync()).Code));

        // Nothing was filed.
        Assert.Equal(HttpStatusCode.NoContent, (await user.Http.GetAsync("/api/host-applications/mine")).StatusCode);
    }

    // ── the admin's list ──

    [Fact]
    public async Task Only_admins_see_the_list_which_names_the_applicant_and_the_demo_venues_near_the_pin()
    {
        var admin = await app.AdminAsync();
        var (lat, lng) = TestApp.NewSpot();
        var (_, near) = await DemoHostAsync(lat + 0.0009, lng, "Demo Near");      // ~100 m
        var (_, nearest) = await DemoHostAsync(lat + 0.0002, lng, "Demo Nearest"); // ~22 m
        var (_, far) = await DemoHostAsync(lat + 0.004, lng, "Demo Far");         // ~445 m
        var realHost = await app.HostAsync();
        await app.WithDb(async db =>
        {
            await db.VenueProfiles.Where(v => v.UserId == realHost.Id.ToString())
                .ExecuteUpdateAsync(s => s.SetProperty(v => v.Latitude, lat).SetProperty(v => v.Longitude, lng));
            return 0;
        });
        var user = await app.UserAsync();
        await app.WithDb(async db =>
        {
            await db.Users.Where(u => u.Id == user.Id.ToString()).ExecuteUpdateAsync(s => s.SetProperty(u => u.DisplayName, "Vule M"));
            return 0;
        });
        var application = await AppliedAsync(user, lat, lng);

        Assert.Equal(HttpStatusCode.Forbidden, (await user.Http.GetAsync("/api/admin/host-applications")).StatusCode);
        var listed = (await ListAsync(admin)).Single(a => a.Id == application.Id);

        Assert.Equal((user.Id, "Vule M", user.Email), (listed.Applicant.UserId, listed.Applicant.DisplayName, listed.Applicant.Email));
        Assert.StartsWith("u", listed.Applicant.Handle);
        Assert.Equal([nearest, near], listed.NearbyDemoVenues.Select(v => v.Id).ToList());
        Assert.InRange(listed.NearbyDemoVenues[0].DistanceM, 15, 30);
        Assert.Equal("Demo Nearest", listed.NearbyDemoVenues[0].VenueName);
        Assert.DoesNotContain(listed.NearbyDemoVenues, v => v.Id == far);
        Assert.DoesNotContain(await ListAsync(admin, "approved"), a => a.Id == application.Id);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.Http.GetAsync("/api/admin/host-applications?status=nope")).StatusCode);
    }

    // ── approving ──

    [Fact]
    public async Task Approving_makes_the_same_account_a_host_with_the_venue_and_tells_them()
    {
        var admin = await app.AdminAsync();
        var user = await app.UserAsync();
        var (lat, lng) = TestApp.NewSpot();
        var application = await AppliedAsync(user, lat, lng, "Club Orbit");

        Assert.Equal(HttpStatusCode.Forbidden, (await user.Http.PostAsync($"/api/admin/host-applications/{application.Id}/approve", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.Http.PostAsync($"/api/admin/host-applications/{application.Id}/approve", null)).StatusCode);

        var host = await app.LoginAsync(user.Email); // a new token carries the role
        Assert.Equal(user.Id, host.Id);
        var venue = await host.Http.GetFromJsonAsync<VenueProfileDto>("/api/hosts/profile");
        Assert.Equal(("Club Orbit", "Bulevar 1", lat, lng), (venue!.VenueName, venue.Address, venue.Latitude, venue.Longitude));
        var mine = await user.Http.GetFromJsonAsync<HostApplicationDto>("/api/host-applications/mine");
        Assert.Equal("approved", mine!.Status);
        Assert.NotNull(mine.ReviewedAt);
        Assert.Contains(await ListAsync(admin, "approved"), a => a.Id == application.Id);

        var mail = Assert.Single(app.Email.SentTo(user.Email));
        Assert.Equal("You're in — FindMyParty", mail.Subject);
        Assert.Contains("Switch to host", mail.Text);
        Assert.Contains("Switch to host", mail.Html);
        var push = Assert.Single(app.Notifier.SentTo(user.Id, HostApplicationService.ApprovedPush));
        Assert.Equal(application.Id, Data(push).GetProperty("applicationId").GetGuid());

        // Decided once: approving or rejecting again is refused.
        var again = await admin.Http.PostAsync($"/api/admin/host-applications/{application.Id}/approve", null);
        Assert.Equal((HttpStatusCode.Conflict, "application_closed"), (again.StatusCode, (await again.ProblemAsync()).Code));
        var reject = await admin.Http.PostAsJsonAsync($"/api/admin/host-applications/{application.Id}/reject", new { reason = "No." });
        Assert.Equal((HttpStatusCode.Conflict, "application_closed"), (reject.StatusCode, (await reject.ProblemAsync()).Code));
    }

    [Fact]
    public async Task Without_an_address_the_venue_gets_an_empty_one_and_an_unknown_application_is_not_found()
    {
        var admin = await app.AdminAsync();
        var user = await app.UserAsync();
        var response = await user.Http.PostAsJsonAsync("/api/host-applications",
            new { venueName = "No Street", latitude = 42.44, longitude = 19.26, role = "promoter", phone = "067123456" });
        var application = (await response.Content.ReadFromJsonAsync<HostApplicationDto>())!;

        (await admin.Http.PostAsJsonAsync($"/api/admin/host-applications/{application.Id}/approve", new { })).EnsureSuccessStatusCode();

        var address = await app.WithDb(db => db.VenueProfiles.Where(v => v.UserId == user.Id.ToString()).Select(v => v.Address).SingleAsync());
        Assert.Equal("", address);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.Http.PostAsync($"/api/admin/host-applications/{Guid.NewGuid()}/approve", null)).StatusCode);
    }

    [Fact]
    public async Task Only_a_demo_venue_can_be_claimed()
    {
        var admin = await app.AdminAsync();
        var realHost = await app.HostAsync();
        var realVenue = await app.WithDb(db => db.VenueProfiles.Where(v => v.UserId == realHost.Id.ToString()).Select(v => v.Id).SingleAsync());
        var user = await app.UserAsync();
        var application = await AppliedAsync(user, 42.44, 19.26);

        var response = await admin.Http.PostAsJsonAsync($"/api/admin/host-applications/{application.Id}/approve", new { claimVenueId = realVenue });
        var unknown = await admin.Http.PostAsJsonAsync($"/api/admin/host-applications/{application.Id}/approve", new { claimVenueId = Guid.NewGuid() });

        Assert.Equal((HttpStatusCode.BadRequest, "not_a_demo_venue"), (response.StatusCode, (await response.ProblemAsync()).Code));
        Assert.Equal((HttpStatusCode.BadRequest, "not_a_demo_venue"), (unknown.StatusCode, (await unknown.ProblemAsync()).Code));
        Assert.Equal("pending", (await user.Http.GetFromJsonAsync<HostApplicationDto>("/api/host-applications/mine"))!.Status);
        Assert.Equal(realHost.Id.ToString(), await app.WithDb(db => db.VenueProfiles.Where(v => v.Id == realVenue).Select(v => v.UserId).SingleAsync()));
    }

    [Fact]
    public async Task Claiming_a_demo_venue_hands_over_the_building_and_clears_what_the_demo_left_on_it()
    {
        var admin = await app.AdminAsync();
        var (lat, lng) = TestApp.NewSpot();
        var (demoHost, venueId) = await DemoHostAsync(lat, lng, "Demo Monkey");

        // An upcoming demo party a real guest holds a pass on, one only demo guests hold, and a past one.
        var withGuest = await app.PublishedPartyAsync(demoHost); // demo hosts are never held for review
        var guest = await app.UserAsync();
        await guest.BookedAsync(withGuest);
        var demoOnly = await app.PublishedPartyAsync(demoHost);
        var demoGuest = await app.UserAsync($"demo-guest-{Guid.NewGuid():N}@{DemoSeeder.EmailDomain}");
        await demoGuest.BookedAsync(demoOnly);
        var past = await app.DraftPartyAsync(demoHost);
        await app.WithDb(async db =>
        {
            var start = DateTime.UtcNow.AddDays(-7);
            await db.Parties.Where(p => p.Id == past).ExecuteUpdateAsync(s => s
                .SetProperty(p => p.Status, PartyStatus.Published).SetProperty(p => p.StartsAt, start).SetProperty(p => p.EndsAt, start.AddHours(5)));
            db.Set<SignBooking>().Add(new SignBooking
            {
                Id = Guid.NewGuid(), BookedByUserId = demoHost.Id, VenueId = venueId, AdvertiserName = "Demo Monkey", Text = "NEON|FRIDAY",
                ColorTop = "#ffffff", ColorBottom = "#ffffff", Ink = "#000000", StartsOn = DateOnly.FromDateTime(DateTime.UtcNow),
                EndsOn = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(6), Status = SignBooking.Approved, CreatedAt = DateTime.UtcNow,
            });
            db.Set<VenuePerk>().Add(new VenuePerk { VenueId = venueId, Kind = PerkKinds.SkipLine, Enabled = true, UpdatedAt = DateTime.UtcNow });
            await db.SaveChangesAsync();
            return 0;
        });

        var user = await app.UserAsync();
        var application = await AppliedAsync(user, lat + 0.0001, lng, "Monkey Bar");
        var listed = (await ListAsync(admin)).Single(a => a.Id == application.Id);
        Assert.Equal(venueId, Assert.Single(listed.NearbyDemoVenues).Id);

        var approve = await admin.Http.PostAsJsonAsync($"/api/admin/host-applications/{application.Id}/approve", new { claimVenueId = venueId });
        Assert.Equal(HttpStatusCode.NoContent, approve.StatusCode);

        // The same row (id, building, place) now belongs to the applicant, under the name they gave.
        var venue = await app.WithDb(db => db.VenueProfiles.AsNoTracking().SingleAsync(v => v.Id == venueId));
        Assert.Equal((user.Id.ToString(), "Monkey Bar", "Bulevar 1", lat, lng), (venue.UserId, venue.VenueName, venue.Address, venue.Latitude, venue.Longitude));
        Assert.Equal((18.0, "Club"), (venue.BuildingHeightM, venue.Kind));
        Assert.NotNull(venue.Footprint);
        var host = await app.LoginAsync(user.Email);
        Assert.Equal("Monkey Bar", (await host.Http.GetFromJsonAsync<VenueProfileDto>("/api/hosts/profile"))!.VenueName);

        // The demo's parties are gone from the venue; the real guest was told theirs is cancelled.
        var parties = await app.WithDb(db => db.Parties.AsNoTracking().Where(p => p.Id == withGuest || p.Id == demoOnly || p.Id == past).ToListAsync());
        Assert.All(parties, p => Assert.Null(p.VenueId));
        Assert.True(parties.Single(p => p.Id == withGuest) is { IsDeleted: true, Status: PartyStatus.Cancelled });
        Assert.True(parties.Single(p => p.Id == demoOnly) is { IsDeleted: true, Status: PartyStatus.Published });
        Assert.False(parties.Single(p => p.Id == past).IsDeleted);
        Assert.Single(app.Notifier.SentTo(guest.Id, "party_cancelled"));
        Assert.Equal(BookingStatus.Cancelled, await app.WithDb(db => db.Bookings.Where(b => b.UserId == guest.Id && b.PartyId == withGuest).Select(b => b.Status).SingleAsync()));
        var page = await app.CreateClient().GetFromJsonAsync<JsonElement>($"/api/venues/{venueId}");
        Assert.Equal(0, page.GetProperty("parties").GetArrayLength());
        Assert.Empty((await host.Http.GetFromJsonAsync<List<HostPartyResponse>>("/api/parties/mine"))!);

        // Demo signs and perk switches go; the new host sets their own.
        Assert.All(await app.WithDb(db => db.Set<SignBooking>().Where(b => b.VenueId == venueId).Select(b => b.Status).ToListAsync()),
            status => Assert.Equal(SignBooking.Cancelled, status));
        Assert.False(await app.WithDb(db => db.Set<VenuePerk>().AnyAsync(p => p.VenueId == venueId)));
        Assert.Equal(application.Id, await app.WithDb(db => db.Set<HostApplication>().Where(a => a.ClaimedVenueId == venueId).Select(a => a.Id).SingleAsync()));
    }

    [Fact]
    public async Task Claiming_removes_the_demo_venues_door_logins()
    {
        var admin = await app.AdminAsync();
        var (lat, lng) = TestApp.NewSpot();
        var (_, venueId) = await DemoHostAsync(lat, lng);
        var doorUser = await app.UserAsync();
        await app.WithDb(async db =>
        {
            db.Set<DoorStaff>().Add(new DoorStaff { Id = Guid.NewGuid(), VenueId = venueId, UserId = doorUser.Id.ToString(), Name = "Door", DoorName = "Door 1", CreatedAt = DateTime.UtcNow });
            await db.SaveChangesAsync();
            return 0;
        });
        var user = await app.UserAsync();
        var application = await AppliedAsync(user, lat, lng);

        (await admin.Http.PostAsJsonAsync($"/api/admin/host-applications/{application.Id}/approve", new { claimVenueId = venueId })).EnsureSuccessStatusCode();

        Assert.False(await app.WithDb(db => db.Set<DoorStaff>().AnyAsync(s => s.VenueId == venueId)));
        Assert.False(await app.WithDb(db => db.Users.AnyAsync(u => u.Id == doorUser.Id.ToString())));
    }

    // ── rejecting ──

    [Fact]
    public async Task Rejecting_says_why_and_the_user_can_apply_again()
    {
        var admin = await app.AdminAsync();
        var user = await app.UserAsync();
        var application = await AppliedAsync(user, 42.44, 19.26);

        var noReason = await admin.Http.PostAsJsonAsync($"/api/admin/host-applications/{application.Id}/reject", new { reason = " " });
        Assert.Equal(HttpStatusCode.BadRequest, noReason.StatusCode);
        var tooLong = await admin.Http.PostAsJsonAsync($"/api/admin/host-applications/{application.Id}/reject", new { reason = new string('x', 301) });
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
        var rejected = await admin.Http.PostAsJsonAsync($"/api/admin/host-applications/{application.Id}/reject", new { reason = "We could not reach you." });
        Assert.Equal(HttpStatusCode.NoContent, rejected.StatusCode);

        var mine = await user.Http.GetFromJsonAsync<HostApplicationDto>("/api/host-applications/mine");
        Assert.Equal(("rejected", "We could not reach you."), (mine!.Status, mine.RejectReason));
        var push = Assert.Single(app.Notifier.SentTo(user.Id, HostApplicationService.RejectedPush));
        Assert.Equal("We could not reach you.", push.Body);
        var mail = Assert.Single(app.Email.SentTo(user.Email));
        Assert.Contains("We could not reach you.", mail.Text);
        Assert.False(await app.WithDb(db => db.UserRoles.AnyAsync(r => r.UserId == user.Id.ToString() && db.Roles.Any(x => x.Id == r.RoleId && x.Name == Roles.Host))));

        var second = await AppliedAsync(user, 42.44, 19.26, "Club Orbit Two");
        Assert.Equal(second.Id, (await user.Http.GetFromJsonAsync<HostApplicationDto>("/api/host-applications/mine"))!.Id);
        Assert.Contains(await ListAsync(admin, "rejected"), a => a.Id == application.Id);
    }

    // ── account deletion ──

    [Fact]
    public async Task Deleting_the_account_deletes_its_applications()
    {
        var user = await app.UserAsync();
        await AppliedAsync(user, 42.44, 19.26);

        (await user.Http.DeleteAsync("/api/auth/account")).EnsureSuccessStatusCode();

        Assert.False(await app.WithDb(db => db.Set<HostApplication>().AnyAsync(a => a.UserId == user.Id)));
    }

    // ── finding a user to onboard ──

    [Fact]
    public async Task Admins_find_users_by_email_handle_or_name_with_their_roles()
    {
        var admin = await app.AdminAsync();
        var tag = Guid.NewGuid().ToString("N")[..10];
        var byEmail = await app.UserAsync($"{tag}-mail@example.test");
        var byName = await app.UserAsync();
        await app.WithDb(async db =>
        {
            await db.Users.Where(u => u.Id == byName.Id.ToString()).ExecuteUpdateAsync(s => s.SetProperty(u => u.DisplayName, $"Vule {tag.ToUpperInvariant()}"));
            return 0;
        });
        var host = await app.HostAsync();
        var hostHandle = await app.WithDb(db => db.Users.Where(u => u.Id == host.Id.ToString()).Select(u => u.UserName!).SingleAsync());

        var found = (await admin.Http.GetFromJsonAsync<List<AdminUserDto>>($"/api/admin/users?q={tag}"))!;
        Assert.Equal([byEmail.Id, byName.Id], found.Select(u => u.UserId).OrderBy(id => id == byEmail.Id ? 0 : 1).ToList());
        Assert.Equal($"Vule {tag.ToUpperInvariant()}", found.Single(u => u.UserId == byName.Id).DisplayName);
        Assert.Equal(["User"], found.Single(u => u.UserId == byEmail.Id).Roles);
        Assert.Equal(byEmail.Email, found.Single(u => u.UserId == byEmail.Id).Email);

        var hosts = (await admin.Http.GetFromJsonAsync<List<AdminUserDto>>($"/api/admin/users?q={hostHandle.ToUpperInvariant()}"))!;
        var hostRow = Assert.Single(hosts);
        Assert.Equal((host.Id, hostHandle), (hostRow.UserId, hostRow.Handle));
        Assert.Contains("Host", hostRow.Roles);

        var tooShort = await admin.Http.GetAsync("/api/admin/users?q=a");
        Assert.Equal((HttpStatusCode.BadRequest, "query_too_short"), (tooShort.StatusCode, (await tooShort.ProblemAsync()).Code));
        Assert.True((await admin.Http.GetFromJsonAsync<List<AdminUserDto>>("/api/admin/users?q=example.test"))!.Count <= 20);
        Assert.Equal(HttpStatusCode.Forbidden, (await byEmail.Http.GetAsync($"/api/admin/users?q={tag}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.Http.GetAsync("/api/users")).StatusCode); // the old list still works
    }
}
