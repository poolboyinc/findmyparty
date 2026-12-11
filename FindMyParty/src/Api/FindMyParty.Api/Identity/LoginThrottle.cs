using System.Threading.RateLimiting;

namespace FindMyParty.Api.Identity;

/// <summary>
/// Password attempts per address and account together (RateLimits:AuthPerMinute, default 10 a minute). Keyed on both,
/// so a venue's Wi-Fi or a carrier's shared address does not make everyone behind it wait for one person's typos,
/// while guessing one account's password from one address stays slow. The account lockout covers guessing from many.
/// </summary>
public sealed class LoginThrottle : IDisposable
{
    private readonly PartitionedRateLimiter<string> _limiter;

    public LoginThrottle(IConfiguration config)
    {
        var perMinute = config.GetValue("RateLimits:AuthPerMinute", 10);
        _limiter = PartitionedRateLimiter.Create<string, string>(key => RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = perMinute,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        }));
    }

    /// <summary>False when this address has tried this account too often this minute.</summary>
    public bool TryAcquire(HttpContext context, string login)
    {
        var address = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        using var lease = _limiter.AttemptAcquire($"{address}|{login.Trim().ToUpperInvariant()}");
        return lease.IsAcquired;
    }

    public void Dispose() => _limiter.Dispose();
}
