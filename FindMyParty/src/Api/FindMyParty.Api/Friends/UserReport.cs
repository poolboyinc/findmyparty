using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FindMyParty.Api.Friends;

/// <summary>
/// Someone reported someone, or something (a party, a venue, a sign). Stays "open" until the platform admin acts on it.
/// A report about content names the content (`Kind`, `TargetId`) and, as the reported person, whoever owns it.
/// </summary>
public class UserReport
{
    public static readonly string[] Reasons = ["harassment", "fakeProfile", "spam", "other"];
    public static readonly string[] ContentReasons = ["spam", "offensive", "misleading", "other"];
    public static readonly string[] ContentKinds = ["party", "venue", "sign"];
    /// <summary>`removeContent` only on a report about content: takes the party, sign or venue picture down.</summary>
    public static readonly string[] Actions = ["dismiss", "suspendSharing", "ban", "removeContent"];
    public const string UserKind = "user";
    public const string Open = "open";
    public const string Resolved = "resolved";

    public Guid Id { get; set; }
    public Guid ReporterId { get; set; }
    public Guid ReportedUserId { get; set; }
    /// <summary>"user", or "party", "venue", "sign" for a report about content.</summary>
    public string Kind { get; set; } = UserKind;
    /// <summary>The party, venue or sign reported; null for a report about a person.</summary>
    public Guid? TargetId { get; set; }
    public string Reason { get; set; } = default!;
    public string? Note { get; set; }
    public string Status { get; set; } = Open;
    public string? Action { get; set; }
    public Guid? ResolvedByUserId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? ResolvedAt { get; set; }
}

public class UserReportConfig : IEntityTypeConfiguration<UserReport>
{
    public void Configure(EntityTypeBuilder<UserReport> r)
    {
        r.HasKey(x => x.Id);
        r.Property(x => x.Reason).HasMaxLength(20).IsRequired();
        r.Property(x => x.Note).HasMaxLength(500);
        r.Property(x => x.Status).HasMaxLength(10).IsRequired();
        r.Property(x => x.Action).HasMaxLength(20);
        r.Property(x => x.Kind).HasMaxLength(10).IsRequired().HasDefaultValue(UserReport.UserKind);
        r.HasIndex(x => x.Status);
        r.HasIndex(x => new { x.ReporterId, x.CreatedAt });
        r.HasIndex(x => x.ReportedUserId);
    }
}
