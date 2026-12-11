using FindMyParty.Api.Common;
using FindMyParty.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace FindMyParty.Api.Friends;

public class FriendsFeature : IFeature
{
    public void Add(IServiceCollection services, IConfiguration config)
    {
        services.AddScoped<People>();
        services.AddScoped<FriendService>();
        services.AddScoped<PresenceService>();
        services.AddScoped<ReportService>();
        services.AddScoped<ReportAlerts>();
        services.AddScoped<FriendsHereEnricher>();
        services.AddScoped<IPartyEnricher>(sp => sp.GetRequiredService<FriendsHereEnricher>());
        services.AddScoped<IPartyDetailEnricher>(sp => sp.GetRequiredService<FriendsHereEnricher>());
        services.AddScoped<IVenueEnricher>(sp => sp.GetRequiredService<FriendsHereEnricher>());
        services.AddScoped<IVenueDetailEnricher>(sp => sp.GetRequiredService<FriendsHereEnricher>());
        services.AddScoped<IAccountCleanup, FriendsCleanup>();
    }
}

/// <summary>
/// A deleted account leaves no edges: friendships, blocks and its request log go. Reports stay: one about the account
/// is kept as it is (a record the admin may still need), one it filed loses its reporter.
/// </summary>
public class FriendsCleanup(AppDbContext db) : IAccountCleanup
{
    public async Task DeleteAsync(Guid userId, CancellationToken ct)
    {
        await db.Set<Friendship>().Where(f => f.UserLowId == userId || f.UserHighId == userId).ExecuteDeleteAsync(ct);
        await db.Set<UserBlock>().Where(b => b.BlockerId == userId || b.BlockedId == userId).ExecuteDeleteAsync(ct);
        await db.Set<UserReport>().Where(r => r.ReporterId == userId).ExecuteUpdateAsync(s => s.SetProperty(r => r.ReporterId, Guid.Empty), ct);
        await db.Set<FriendRequestLog>().Where(l => l.FromUserId == userId || l.ToUserId == userId).ExecuteDeleteAsync(ct);
    }
}
