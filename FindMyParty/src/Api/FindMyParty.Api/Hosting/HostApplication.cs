using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FindMyParty.Api.Hosting;

/// <summary>
/// A signed-in user asking to host one venue. An admin approves it (the same account gets the Host role and a venue,
/// new or a demo venue claimed for it) or rejects it with a reason; after a rejection the user may apply again.
/// </summary>
public class HostApplication
{
    public const string Pending = "pending";
    public const string Approved = "approved";
    public const string Rejected = "rejected";
    public static readonly string[] Statuses = [Pending, Approved, Rejected];
    public static readonly string[] ApplicantRoles = ["owner", "manager", "promoter"];

    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public string Status { get; set; } = Pending;

    public string VenueName { get; set; } = default!;
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public string? Address { get; set; }
    /// <summary>The city nearest the pin.</summary>
    public string CitySlug { get; set; } = default!;
    /// <summary>"owner", "manager" or "promoter".</summary>
    public string Role { get; set; } = default!;
    public string Phone { get; set; } = default!;
    /// <summary>Without the leading @.</summary>
    public string? Instagram { get; set; }
    /// <summary>Free text, e.g. "Fri, Sat".</summary>
    public string? Nights { get; set; }
    public int? Capacity { get; set; }
    public string? Note { get; set; }

    public string? RejectReason { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? ReviewedAt { get; set; }
    public Guid? ReviewedByUserId { get; set; }
    /// <summary>The venue the approval made or handed over.</summary>
    public Guid? VenueId { get; set; }
    /// <summary>
    /// Set when the approval handed over a demo venue. The demo seeder never touches a venue named here again
    /// (DemoSeeder.ReleasedVenueIdsAsync).
    /// </summary>
    public Guid? ClaimedVenueId { get; set; }
}

public class HostApplicationConfig : IEntityTypeConfiguration<HostApplication>
{
    public void Configure(EntityTypeBuilder<HostApplication> a)
    {
        a.ToTable("HostApplications");
        a.HasKey(x => x.Id);
        a.Property(x => x.Status).HasMaxLength(10).IsRequired();
        a.Property(x => x.VenueName).HasMaxLength(80).IsRequired();
        a.Property(x => x.Address).HasMaxLength(200);
        a.Property(x => x.CitySlug).HasMaxLength(40).IsRequired();
        a.Property(x => x.Role).HasMaxLength(10).IsRequired();
        a.Property(x => x.Phone).HasMaxLength(30).IsRequired();
        a.Property(x => x.Instagram).HasMaxLength(60);
        a.Property(x => x.Nights).HasMaxLength(120);
        a.Property(x => x.Note).HasMaxLength(500);
        a.Property(x => x.RejectReason).HasMaxLength(300);
        a.HasIndex(x => new { x.UserId, x.CreatedAt });
        a.HasIndex(x => new { x.Status, x.CreatedAt });
        a.HasIndex(x => x.ClaimedVenueId);
        // One open application per person, also when two arrive at once.
        a.HasIndex(x => x.UserId).IsUnique().HasFilter("\"Status\" = 'pending'").HasDatabaseName("IX_HostApplications_UserId_Pending");
    }
}
