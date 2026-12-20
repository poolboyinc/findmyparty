using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FindMyParty.Api.Common;
using FindMyParty.Api.Demo;
using FindMyParty.Api.Hosting;
using FindMyParty.Api.Identity;
using FindMyParty.Api.Parties;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FindMyParty.Api.Tests;

/// <summary>A new host's first two parties wait for an admin before they go live.</summary>
[Collection("api")]
public class PartyReviewTests(TestApp app)
{
    private static object BodyAt(double lat, double lng, string title = "First Night") => new
    {
        title, description = "A party.", price = 5, capacity = 10,
        startsAt = DateTime.UtcNow.AddHours(4), endsAt = DateTime.UtcNow.AddHours(9),
        latitude = lat, longitude = lng, genre = "Techno",
    };

    private static async Task<Guid> DraftAsync(Actor host, object? body = null)
    {
        var created = await host.Http.PostAsJsonAsync("/api/parties", body ?? TestApp.PartyBody());
        created.EnsureSuccessStatusCode();
        return (await created.Content.ReadFromJsonAsync<TestApp.IdBody>())!.Id;
    }

    private static async Task<HostPartyResponse> PublishAsync(Actor host, Guid id)
    {
        var response = await host.Http.PostAsync($"/api/parties/{id}/publish", null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<HostPartyResponse>())!;
    }

    private static async Task<List<ReviewPartyResponse>> QueueAsync(Actor admin) =>
        (await admin.Http.GetFromJsonAsync<List<ReviewPartyResponse>>("/api/admin/parties/review"))!;

    private static JsonElement Data(Push push) => JsonSerializer.SerializeToElement(push.Data, new JsonSerializerOptions(JsonSerializerDefaults.Web));

    [Fact]
    public async Task A_new_hosts_party_goes_to_review_and_the_admins_are_told()
    {
        var admin = await app.AdminAsync();
        var host = await app.NewHostAsync();
        var id = await DraftAsync(host);

        var published = await PublishAsync(host, id);

        Assert.Equal((id, "InReview"), (published.Id, published.Status));
        var raw = await (await host.Http.GetAsync("/api/parties/mine")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("InReview", raw.EnumerateArray().Single(p => p.GetProperty("id").GetGuid() == id).GetProperty("status").GetString());
        var push = Assert.Single(app.Notifier.SentTo(admin.Id, PartyReview.NeededPush).Where(p => Data(p).GetProperty("partyId").GetGuid() == id));
        Assert.Contains("Neon Friday", push.Body);
    }

    [Fact]
    public async Task A_party_in_review_is_seen_by_its_host_and_the_admins_only_and_cannot_be_booked()
    {
        var admin = await app.AdminAsync();
        var host = await app.NewHostAsync();
        var (lat, lng) = TestApp.NewSpot();
        var venueId = await app.WithDb(async db =>
        {
            await db.VenueProfiles.Where(v => v.UserId == host.Id.ToString()).ExecuteUpdateAsync(s => s.SetProperty(v => v.Latitude, lat).SetProperty(v => v.Longitude, lng));
            return await db.VenueProfiles.Where(v => v.UserId == host.Id.ToString()).Select(v => v.Id).SingleAsync();
        });
        var id = await DraftAsync(host, BodyAt(lat, lng));
        await PublishAsync(host, id);
        var guest = await app.UserAsync();

        Assert.Equal(HttpStatusCode.OK, (await host.Http.GetAsync($"/api/parties/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.Http.GetAsync($"/api/parties/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await guest.Http.GetAsync($"/api/parties/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await app.CreateClient().GetAsync($"/api/parties/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await app.CreateClient().GetAsync($"/api/parties/{id}/availability")).StatusCode);
        var feed = await app.CreateClient().GetFromJsonAsync<List<PartyResponse>>($"/api/parties?lat={lat}&lng={lng}&radiusKm=1");
        Assert.DoesNotContain(feed!, p => p.Id == id);
        var venue = await app.CreateClient().GetFromJsonAsync<JsonElement>($"/api/venues/{venueId}");
        Assert.Equal(0, venue.GetProperty("parties").GetArrayLength());
        var booking = await guest.BookAsync(id);
        Assert.Equal((HttpStatusCode.Conflict, "not_bookable"), (booking.StatusCode, (await booking.ProblemAsync()).Code));
    }

    [Fact]
    public async Task The_host_can_still_change_or_cancel_a_party_in_review()
    {
        var host = await app.NewHostAsync();
        var id = await DraftAsync(host);
        await PublishAsync(host, id);

        var edit = await host.Http.PatchAsJsonAsync($"/api/parties/{id}", BodyAt(42.4411, 19.2594, "Renamed Night"));
        Assert.Equal(HttpStatusCode.NoContent, edit.StatusCode);
        var party = await app.WithDb(db => db.Parties.AsNoTracking().SingleAsync(p => p.Id == id));
        Assert.Equal(("Renamed Night", PartyStatus.InReview), (party.Title, party.Status));

        Assert.Equal(HttpStatusCode.NoContent, (await host.Http.PostAsync($"/api/parties/{id}/cancel", null)).StatusCode);
        Assert.Equal(PartyStatus.Cancelled, await app.WithDb(db => db.Parties.Where(p => p.Id == id).Select(p => p.Status).SingleAsync()));
    }

    [Fact]
    public async Task The_review_queue_lists_waiting_parties_oldest_first_with_the_host()
    {
        var admin = await app.AdminAsync();
        var host = await app.NewHostAsync();
        var first = await DraftAsync(host);
        var second = await DraftAsync(host);
        await PublishAsync(host, first);
        await PublishAsync(host, second);
        var handle = await app.WithDb(db => db.Users.Where(u => u.Id == host.Id.ToString()).Select(u => u.UserName!).SingleAsync());

        Assert.Equal(HttpStatusCode.Forbidden, (await host.Http.GetAsync("/api/admin/parties/review")).StatusCode);
        var queue = await QueueAsync(admin);
        var mine = queue.Where(p => p.Host.UserId == host.Id).ToList();

        Assert.Equal([first, second], mine.Select(p => p.Id).ToList());
        Assert.Equal((handle, "Test venue", "InReview", "Neon Friday"), (mine[0].Host.Handle, mine[0].Host.VenueName, mine[0].Status, mine[0].Title));
        Assert.True(queue.IndexOf(mine[0]) < queue.IndexOf(mine[1]));
    }

    [Fact]
    public async Task Approving_publishes_tells_followers_and_the_host_and_counts_towards_trust()
    {
        var admin = await app.AdminAsync();
        var host = await app.NewHostAsync();
        var venueId = await app.WithDb(db => db.VenueProfiles.Where(v => v.UserId == host.Id.ToString()).Select(v => v.Id).SingleAsync());
        var follower = await app.UserAsync();
        (await follower.Http.PutAsync($"/api/venues/{venueId}/follow", null)).EnsureSuccessStatusCode();
        var id = await DraftAsync(host);
        await PublishAsync(host, id);
        Assert.Empty(app.Notifier.SentTo(follower.Id, "party_published"));

        Assert.Equal(HttpStatusCode.Forbidden, (await host.Http.PostAsync($"/api/admin/parties/{id}/approve", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.Http.PostAsync($"/api/admin/parties/{id}/approve", null)).StatusCode);

        Assert.Equal(PartyStatus.Published, await app.WithDb(db => db.Parties.Where(p => p.Id == id).Select(p => p.Status).SingleAsync()));
        Assert.Single(app.Notifier.SentTo(follower.Id, "party_published"));
        var push = Assert.Single(app.Notifier.SentTo(host.Id, PartyReview.ApprovedPush));
        Assert.Equal(id, Data(push).GetProperty("partyId").GetGuid());
        Assert.Equal(HttpStatusCode.OK, (await app.CreateClient().GetAsync($"/api/parties/{id}")).StatusCode);
        Assert.Equal(1, await app.WithDb(db => db.Users.Where(u => u.Id == host.Id.ToString()).Select(u => u.PartiesApproved).SingleAsync()));
        Assert.DoesNotContain(await QueueAsync(admin), p => p.Id == id);

        var again = await admin.Http.PostAsync($"/api/admin/parties/{id}/approve", null);
        Assert.Equal((HttpStatusCode.Conflict, "party_not_in_review"), (again.StatusCode, (await again.ProblemAsync()).Code));
        Assert.Equal(HttpStatusCode.NotFound, (await admin.Http.PostAsync($"/api/admin/parties/{Guid.NewGuid()}/approve", null)).StatusCode);
    }

    [Fact]
    public async Task Rejecting_sends_it_back_to_draft_with_the_reason()
    {
        var admin = await app.AdminAsync();
        var host = await app.NewHostAsync();
        var id = await DraftAsync(host);
        await PublishAsync(host, id);

        var noReason = await admin.Http.PostAsJsonAsync($"/api/admin/parties/{id}/reject", new { reason = "" });
        Assert.Equal(HttpStatusCode.BadRequest, noReason.StatusCode);
        var rejected = await admin.Http.PostAsJsonAsync($"/api/admin/parties/{id}/reject", new { reason = "Add a real line-up." });
        Assert.Equal(HttpStatusCode.NoContent, rejected.StatusCode);

        Assert.Equal(PartyStatus.Draft, await app.WithDb(db => db.Parties.Where(p => p.Id == id).Select(p => p.Status).SingleAsync()));
        var push = Assert.Single(app.Notifier.SentTo(host.Id, PartyReview.RejectedPush));
        Assert.Equal((id, "Add a real line-up."), (Data(push).GetProperty("partyId").GetGuid(), Data(push).GetProperty("reason").GetString()));
        var mail = Assert.Single(app.Email.SentTo(host.Email));
        Assert.Contains("Add a real line-up.", mail.Text);
        Assert.Equal(0, await app.WithDb(db => db.Users.Where(u => u.Id == host.Id.ToString()).Select(u => u.PartiesApproved).SingleAsync()));

        var twice = await admin.Http.PostAsJsonAsync($"/api/admin/parties/{id}/reject", new { reason = "Again." });
        Assert.Equal((HttpStatusCode.Conflict, "party_not_in_review"), (twice.StatusCode, (await twice.ProblemAsync()).Code));
        // Changed and published again: back in review.
        Assert.Equal("InReview", (await PublishAsync(host, id)).Status);
    }

    [Fact]
    public async Task After_two_approved_parties_a_host_publishes_straight_away_for_good()
    {
        var admin = await app.AdminAsync();
        var host = await app.NewHostAsync();
        for (var i = 0; i < PartyReview.TrustedAfter; i++)
        {
            var id = await DraftAsync(host);
            Assert.Equal("InReview", (await PublishAsync(host, id)).Status);
            (await admin.Http.PostAsync($"/api/admin/parties/{id}/approve", null)).EnsureSuccessStatusCode();
        }

        var third = await DraftAsync(host);
        Assert.Equal("Published", (await PublishAsync(host, third)).Status);
        // Cancelling a live party does not take the trust back.
        (await host.Http.PostAsync($"/api/parties/{third}/cancel", null)).EnsureSuccessStatusCode();
        var fourth = await DraftAsync(host);
        Assert.Equal("Published", (await PublishAsync(host, fourth)).Status);
        Assert.Empty(app.Notifier.SentTo(admin.Id, PartyReview.NeededPush).Where(p => Data(p).GetProperty("partyId").GetGuid() == fourth));
    }

    [Fact]
    public async Task Changing_the_line_up_of_a_live_party_does_not_send_it_back_to_review()
    {
        var admin = await app.AdminAsync();
        var host = await app.NewHostAsync();
        var id = await DraftAsync(host);
        await PublishAsync(host, id);
        (await admin.Http.PostAsync($"/api/admin/parties/{id}/approve", null)).EnsureSuccessStatusCode();

        var acts = await host.Http.PutAsJsonAsync($"/api/parties/{id}/acts", new { acts = new[] { new { name = "Lena K", role = "DJ", startsAt = DateTime.UtcNow.AddHours(5) } } });

        Assert.Equal(HttpStatusCode.NoContent, acts.StatusCode);
        Assert.Equal(PartyStatus.Published, await app.WithDb(db => db.Parties.Where(p => p.Id == id).Select(p => p.Status).SingleAsync()));
    }

    [Fact]
    public async Task Admins_and_demo_hosts_never_wait_for_review()
    {
        var adminHost = await app.NewHostAsync();
        using (var scope = app.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            await users.AddToRoleAsync((await users.FindByIdAsync(adminHost.Id.ToString()))!, Roles.Admin);
        }
        var id = await DraftAsync(adminHost);
        Assert.Equal("Published", (await PublishAsync(adminHost, id)).Status);

        var demo = await app.UserAsync($"demo-{Guid.NewGuid():N}@{DemoSeeder.EmailDomain}");
        var plain = await app.UserAsync();
        using var check = app.Services.CreateScope();
        var review = check.ServiceProvider.GetRequiredService<PartyReview>();
        Assert.False(await review.NeededForAsync(demo.Id));
        Assert.True(await review.NeededForAsync(plain.Id));
    }

    [Fact]
    public async Task A_party_that_ended_while_waiting_cannot_be_approved()
    {
        var admin = await app.AdminAsync();
        var host = await app.NewHostAsync();
        var id = await DraftAsync(host);
        await PublishAsync(host, id);

        using var _ = app.Clock.At(DateTime.UtcNow.AddDays(2));
        var approve = await admin.Http.PostAsync($"/api/admin/parties/{id}/approve", null);

        Assert.Equal((HttpStatusCode.Conflict, "party_over"), (approve.StatusCode, (await approve.ProblemAsync()).Code));
    }
}
