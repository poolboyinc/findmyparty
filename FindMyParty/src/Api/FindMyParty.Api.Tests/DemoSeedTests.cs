using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FindMyParty.Api.Data;
using FindMyParty.Api.Demo;
using Microsoft.AspNetCore.Identity;
using FindMyParty.Api.Identity;
using FindMyParty.Api.Parties;
using FindMyParty.Api.Venues;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FindMyParty.Api.Tests;

/// <summary>Demo data for looking at the app before real venues exist. Each test gets its own empty database.</summary>
[Collection("api")]
public class DemoSeedTests(TestApp app)
{
    private WebApplicationFactory<Program> Seeded(string database, string? ownerEmail = null) => app.With(new()
    {
        ["ConnectionStrings:DefaultConnection"] = app.ConnectionStringFor(database),
        ["Seed:Demo"] = "true",
        ["Seed:OwnerEmail"] = ownerEmail,
    });

    private static string NewDatabase() => "seed_" + Guid.NewGuid().ToString("N")[..10];

    [Fact]
    public async Task Demo_mode_fills_the_city_with_venues_that_have_a_party_on_right_now()
    {
        using var seeded = Seeded(NewDatabase());

        var venues = await seeded.CreateClient().GetFromJsonAsync<List<VenueSummary>>("/api/venues?pageSize=100");

        Assert.Equal(7, venues!.Count);
        Assert.All(venues, v => Assert.NotNull(v.PartyId));
        Assert.Contains(venues, v => v is { Name: "Monkey", CrowdLevel: "200+", CrowdSource: "live" });
        Assert.Contains(venues, v => v.CrowdSource == "expected");
        Assert.True(venues.Select(v => v.CrowdLevel).Distinct().Count() >= 4, "venues should differ in how busy they are");
    }

    [Fact]
    public async Task A_demo_venue_that_was_seeded_somewhere_else_moves_to_its_place_with_its_parties()
    {
        var database = NewDatabase();
        using (var first = Seeded(database))
        {
            await first.CreateClient().GetAsync("/api/venues");
            using var scope = first.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            // As if an earlier version of the demo data had put every venue elsewhere.
            await db.VenueProfiles.ExecuteUpdateAsync(set => set.SetProperty(v => v.Latitude, 42.0).SetProperty(v => v.Longitude, 19.0));
            await db.Parties.ExecuteUpdateAsync(set => set.SetProperty(p => p.Latitude, 42.0).SetProperty(p => p.Longitude, 19.0));
        }

        using var second = Seeded(database);
        var venues = await second.CreateClient().GetFromJsonAsync<List<VenueSummary>>("/api/venues?pageSize=100");

        Assert.All(venues!, v => Assert.InRange(v.Latitude, 42.43, 42.45));
        Assert.All(venues!, v => Assert.InRange(v.Longitude, 19.25, 19.27));
        using var check = second.Services.CreateScope();
        var parties = await check.ServiceProvider.GetRequiredService<AppDbContext>().Parties.Select(p => p.Latitude).ToListAsync();
        Assert.All(parties, latitude => Assert.InRange(latitude, 42.43, 42.45));
    }

    [Fact]
    public async Task Starting_again_does_not_duplicate_the_demo_data()
    {
        var database = NewDatabase();
        using (var first = Seeded(database)) first.CreateClient();
        using var second = Seeded(database);

        var venues = await second.CreateClient().GetFromJsonAsync<List<VenueSummary>>("/api/venues?pageSize=100");
        var parties = await second.CreateClient().GetFromJsonAsync<List<PartyResponse>>("/api/parties?pageSize=100");

        Assert.Equal(7, venues!.Count);
        Assert.Equal(parties!.Count, parties.Select(p => (p.VenueId, p.Title, p.StartsAt)).Distinct().Count());
        Assert.Equal(7, parties.Count(p => p.StartsAt <= DateTime.UtcNow)); // one running party per venue
    }

    [Fact]
    public async Task The_owner_gets_admin_rights_and_runs_the_first_demo_venue()
    {
        var database = NewDatabase();
        var email = $"owner-{Guid.NewGuid():N}@example.test";
        using (var first = Seeded(database))
            (await first.CreateClient().PostAsJsonAsync("/api/auth/register", new { userName = "owner" + Guid.NewGuid().ToString("N")[..8], email, password = Actor.DefaultPassword })).EnsureSuccessStatusCode();

        using var seeded = Seeded(database, ownerEmail: email);
        var client = seeded.CreateClient();
        var tokens = await (await client.PostAsJsonAsync("/api/auth/login", new { email, password = Actor.DefaultPassword })).Content.ReadFromJsonAsync<LoginResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens!.AccessToken);

        var venue = await client.GetFromJsonAsync<VenueProfileDto>("/api/hosts/profile");
        var mine = await client.GetFromJsonAsync<List<HostPartyResponse>>("/api/parties/mine");
        var running = mine!.First(p => p.StartsAt <= DateTime.UtcNow);
        var live = await client.GetAsync($"/api/parties/{running.Id}/live");

        Assert.Equal("Monkey", venue!.VenueName);
        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/users")).StatusCode);
    }

    [Fact]
    public async Task The_half_hourly_refresh_does_not_hand_the_owners_roles_back()
    {
        var database = NewDatabase();
        var email = $"owner-{Guid.NewGuid():N}@example.test";
        using (var first = Seeded(database))
            (await first.CreateClient().PostAsJsonAsync("/api/auth/register", new { userName = "owner" + Guid.NewGuid().ToString("N")[..8], email, password = Actor.DefaultPassword })).EnsureSuccessStatusCode();
        using var seeded = Seeded(database, ownerEmail: email);
        seeded.CreateClient(); // starts it: the owner becomes Admin

        using var scope = seeded.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var owner = (await users.FindByEmailAsync(email))!;
        Assert.True(await users.IsInRoleAsync(owner, Roles.Admin));
        await users.RemoveFromRoleAsync(owner, Roles.Admin);

        await scope.ServiceProvider.GetRequiredService<DemoSeeder>().EnsureAsync(email, CancellationToken.None, grantOwnerRoles: false);

        Assert.False(await users.IsInRoleAsync((await users.FindByEmailAsync(email))!, Roles.Admin));
    }

    [Fact]
    public async Task A_demo_venue_claimed_for_a_real_host_is_never_touched_by_the_refresh_again()
    {
        var database = NewDatabase();
        using var seeded = Seeded(database);
        var anonymous = seeded.CreateClient(); // starts it: the demo city is there

        async Task<HttpClient> SignedInAsync(string? role = null)
        {
            var email = $"u{Guid.NewGuid():N}@example.test";
            (await anonymous.PostAsJsonAsync("/api/auth/register", new { userName = "u" + Guid.NewGuid().ToString("N")[..12], email, password = Actor.DefaultPassword })).EnsureSuccessStatusCode();
            if (role is not null)
            {
                using var scope = seeded.Services.CreateScope();
                var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
                await users.AddToRoleAsync((await users.FindByEmailAsync(email))!, role);
            }
            var tokens = await (await anonymous.PostAsJsonAsync("/api/auth/login", new { email, password = Actor.DefaultPassword })).Content.ReadFromJsonAsync<LoginResponse>();
            var client = seeded.CreateClient();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens!.AccessToken);
            return client;
        }

        var admin = await SignedInAsync(Roles.Admin);
        var applicant = await SignedInAsync();
        Guid kula;
        using (var scope = seeded.Services.CreateScope())
            kula = await scope.ServiceProvider.GetRequiredService<AppDbContext>().VenueProfiles.Where(v => v.VenueName == "Kula").Select(v => v.Id).SingleAsync();
        var applied = await applicant.PostAsJsonAsync("/api/host-applications",
            new { venueName = "Kula Rooftop Bar", latitude = 42.4412, longitude = 19.2649, role = "owner", phone = "+382 67 000 000" });
        var application = (await applied.Content.ReadFromJsonAsync<FindMyParty.Api.Hosting.HostApplicationDto>())!;
        (await admin.PostAsJsonAsync($"/api/admin/host-applications/{application.Id}/approve", new { claimVenueId = kula })).EnsureSuccessStatusCode();

        VenueProfile before;
        using (var scope = seeded.Services.CreateScope())
            before = await scope.ServiceProvider.GetRequiredService<AppDbContext>().VenueProfiles.AsNoTracking().SingleAsync(v => v.Id == kula);

        // The half-hourly refresh, twice, and a restart.
        using (var scope = seeded.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<DemoSeeder>().EnsureAsync(null, CancellationToken.None, grantOwnerRoles: false);
            await scope.ServiceProvider.GetRequiredService<DemoSeeder>().EnsureAsync(null, CancellationToken.None, grantOwnerRoles: false);
        }
        using var restarted = Seeded(database);
        var venues = await restarted.CreateClient().GetFromJsonAsync<List<VenueSummary>>("/api/venues?pageSize=100");

        using var check = restarted.Services.CreateScope();
        var db = check.ServiceProvider.GetRequiredService<AppDbContext>();
        var after = await db.VenueProfiles.AsNoTracking().SingleAsync(v => v.Id == kula);
        Assert.Equal((before.UserId, "Kula Rooftop Bar", before.Latitude, before.Longitude, before.Address, before.Footprint),
            (after.UserId, after.VenueName, after.Latitude, after.Longitude, after.Address, after.Footprint));
        Assert.False(await db.Parties.AnyAsync(p => p.VenueId == kula), "the demo gives the real venue no parties");
        Assert.False(await db.Set<FindMyParty.Api.Signs.SignBooking>().AnyAsync(b => b.VenueId == kula
            && (b.Status == FindMyParty.Api.Signs.SignBooking.Approved || b.Status == FindMyParty.Api.Signs.SignBooking.PendingReview)));
        Assert.False(await db.Set<FindMyParty.Api.Glow.VenuePerk>().AnyAsync(p => p.VenueId == kula));
        Assert.Equal(1, await db.VenueProfiles.CountAsync(v => v.VenueName == "Kula" || v.Id == kula)); // not made again beside it
        // The rest of the demo city carries on.
        Assert.Equal(7, venues!.Count);
        Assert.All(venues.Where(v => v.Id != kula), v => Assert.NotNull(v.PartyId));
        Assert.Null(venues.Single(v => v.Id == kula).PartyId);
    }

    [Fact]
    public async Task Without_demo_mode_nothing_is_added()
    {
        using var plain = app.With(new() { ["ConnectionStrings:DefaultConnection"] = app.ConnectionStringFor(NewDatabase()) });

        var venues = await plain.CreateClient().GetFromJsonAsync<List<VenueSummary>>("/api/venues?pageSize=100");

        Assert.Empty(venues!);
    }
}
