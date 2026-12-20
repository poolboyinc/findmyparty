using FindMyParty.Api.Common;
using FindMyParty.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace FindMyParty.Api.Hosting;

public class HostingFeature : IFeature
{
    public void Add(IServiceCollection services, IConfiguration config)
    {
        services.AddScoped<AdminAlerts>();
        services.AddScoped<HostMail>();
        services.AddScoped<DemoVenueClaim>();
        services.AddScoped<HostApplicationService>();
        services.AddScoped<PartyReview>();
        services.AddScoped<IAccountCleanup, HostingCleanup>();
    }
}

/// <summary>A deleted account's host applications go with it.</summary>
public class HostingCleanup(AppDbContext db) : IAccountCleanup
{
    public Task DeleteAsync(Guid userId, CancellationToken ct) =>
        db.Set<HostApplication>().Where(a => a.UserId == userId).ExecuteDeleteAsync(ct);
}
