using System.Net.Http.Json;
using FindMyParty.Api.Data;
using FindMyParty.Api.Parties;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FindMyParty.Api.Tests;

/// <summary>The demo's holiday season: named parties to New Year's Day, NYE at every venue, made once.</summary>
[Collection("api")]
public class HolidaySeedTests(TestApp app)
{
    private WebApplicationFactory<Program> Seeded(string database) => app.With(new()
    {
        ["ConnectionStrings:DefaultConnection"] = app.ConnectionStringFor(database),
        ["Seed:Demo"] = "true",
    });

    private static string NewDatabase() => "holiday_" + Guid.NewGuid().ToString("N")[..10];

    [Fact]
    public async Task In_mid_December_the_demo_has_the_holiday_parties_and_new_years_eve_everywhere()
    {
        using var _ = app.Clock.At(new DateTime(2026, 12, 10, 20, 0, 0, DateTimeKind.Utc));
        var database = NewDatabase();
        using (var seeded = Seeded(database))
        {
            seeded.CreateClient();
            using var scope = seeded.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var nye = await db.Parties.Where(p => p.StartsAt >= new DateTime(2026, 12, 31, 18, 0, 0, DateTimeKind.Utc) && p.StartsAt < new DateTime(2027, 1, 1, 2, 0, 0, DateTimeKind.Utc))
                .Select(p => new { p.VenueId, p.Title, p.TicketsSold, p.Capacity, Acts = db.Set<PartyAct>().Count(a => a.PartyId == p.Id) }).ToListAsync();

            Assert.Equal(7, nye.Select(p => p.VenueId).Distinct().Count());
            Assert.Contains(nye, p => p.Title == "NYE: Countdown 2027");
            Assert.All(nye, p => Assert.True(p.Acts > 0 && p.TicketsSold > 0 && p.TicketsSold <= p.Capacity, p.Title));
            Assert.True(await db.Parties.AnyAsync(p => p.Title == "New Year's Day Recovery"));
            var passes = await db.Bookings.Where(b => nye.Select(n => n.Title).Contains(db.Parties.First(p => p.Id == b.PartyId).Title)).SumAsync(b => b.TicketCount);
            Assert.Equal(nye.Sum(p => p.TicketsSold), passes);
        }

        // Starting again makes nothing twice.
        using var again = Seeded(database);
        again.CreateClient();
        using var check = again.Services.CreateScope();
        var count = await check.ServiceProvider.GetRequiredService<AppDbContext>().Parties.CountAsync(p => p.Title.StartsWith("NYE"));
        Assert.Equal(8, count); // seven on the night, and Dr. House's warm-up the night before
    }

    [Fact]
    public async Task After_the_season_nothing_is_made()
    {
        using var _ = app.Clock.At(new DateTime(2027, 2, 10, 20, 0, 0, DateTimeKind.Utc));
        using var seeded = Seeded(NewDatabase());
        seeded.CreateClient();
        using var scope = seeded.Services.CreateScope();
        Assert.False(await scope.ServiceProvider.GetRequiredService<AppDbContext>().Parties.AnyAsync(p => p.Title.StartsWith("NYE")));
    }

    [Fact]
    public async Task Venues_own_signs_carry_the_new_year_in_the_holiday_weeks_and_brand_signs_run_on()
    {
        using var _ = app.Clock.At(new DateTime(2026, 12, 10, 20, 0, 0, DateTimeKind.Utc));
        using var seeded = Seeded(NewDatabase());
        var client = seeded.CreateClient();

        using var scope = seeded.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var nyeWeek = new DateOnly(2026, 12, 28);
        var texts = await db.Set<FindMyParty.Api.Signs.SignBooking>().Where(b => b.StartsOn == nyeWeek).Select(b => b.Text).ToListAsync();
        Assert.Contains("NYE|ROOFTOP", texts);
        Assert.Contains("VOLT", texts);
        Assert.DoesNotContain("NEON|FRIDAY", texts); // waiting for review: this week only
        var now = await client.GetFromJsonAsync<List<System.Text.Json.JsonElement>>("/api/signs?city=podgorica");
        Assert.Contains(now!, s => s.GetProperty("text").GetString() == "KULA"); // this week is not a holiday week
    }
}
