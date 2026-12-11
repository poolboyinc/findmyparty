using System.Security.Cryptography;
using System.Text;
using FindMyParty.Api.Common;
using FindMyParty.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FindMyParty.Api.Identity;

/// <summary>
/// What is left of a banned account once it is gone: a SHA-256 of its normalized email or of a sign-in provider's
/// subject ("google:{sub}"), so the same person cannot simply register again with it. Never the address itself.
/// </summary>
public class BannedIdentity
{
    public const string Email = "email";
    public const string Provider = "provider";

    public string Hash { get; set; } = default!;
    public string Kind { get; set; } = default!;
    public DateTime CreatedAt { get; set; }
}

public class BannedIdentityConfig : IEntityTypeConfiguration<BannedIdentity>
{
    public void Configure(EntityTypeBuilder<BannedIdentity> b)
    {
        b.ToTable("BannedIdentities");
        b.HasKey(x => x.Hash);
        b.Property(x => x.Hash).HasMaxLength(64);
        b.Property(x => x.Kind).HasMaxLength(10).IsRequired();
    }
}

/// <summary>Bans: telling a banned account apart from a few wrong passwords, and remembering who was banned.</summary>
public static class Bans
{
    /// <summary>
    /// A ban is a lockout that never ends (ReportService.Banned, year 9999); wrong passwords lock for minutes.
    /// Anything more than ten years ahead counts as a ban.
    /// </summary>
    public static bool IsBanned(DateTimeOffset? lockoutEnd, DateTimeOffset now) => lockoutEnd is { } end && end > now.AddYears(10);

    public static bool IsBanned(ApplicationUser user, DateTimeOffset now) => IsBanned(user.LockoutEnd, now);

    /// <summary>The account is closed: the same answer wherever a banned account tries to get in with proof of who it is.</summary>
    public static ApiException Closed() => new(StatusCodes.Status403Forbidden, "This account has been closed.", "account_closed");

    public static string EmailHash(string email) => Sha256("email:" + email.Trim().ToUpperInvariant());

    public static string ProviderHash(string provider, string subject) => Sha256($"{provider.Trim().ToLowerInvariant()}:{subject}");

    private static string Sha256(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    /// <summary>True when this email or one of these provider subjects belonged to a banned account.</summary>
    public static Task<bool> IsBannedIdentityAsync(AppDbContext db, string? email, IEnumerable<(string Provider, string Subject)> logins, CancellationToken ct)
    {
        var hashes = logins.Select(l => ProviderHash(l.Provider, l.Subject)).ToList();
        if (!string.IsNullOrWhiteSpace(email)) hashes.Add(EmailHash(email));
        return hashes.Count == 0 ? Task.FromResult(false) : db.Set<BannedIdentity>().AnyAsync(b => hashes.Contains(b.Hash), ct);
    }

    /// <summary>Remembers the account's email and sign-in subjects as banned. Safe to call again.</summary>
    public static async Task RememberAsync(AppDbContext db, string userId, DateTime now, CancellationToken ct)
    {
        var email = await db.Users.Where(u => u.Id == userId).Select(u => u.Email).FirstOrDefaultAsync(ct);
        var logins = await db.UserLogins.Where(l => l.UserId == userId).Select(l => new { l.LoginProvider, l.ProviderKey }).ToListAsync(ct);
        var rows = logins.Select(l => (Hash: ProviderHash(l.LoginProvider, l.ProviderKey), Kind: BannedIdentity.Provider)).ToList();
        if (!string.IsNullOrWhiteSpace(email)) rows.Add((EmailHash(email), BannedIdentity.Email));

        // Two bans of the same person at once must not fail each other.
        foreach (var (hash, kind) in rows.DistinctBy(r => r.Hash))
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT INTO \"BannedIdentities\" (\"Hash\", \"Kind\", \"CreatedAt\") VALUES ({hash}, {kind}, {now}) ON CONFLICT DO NOTHING", ct);
    }
}
