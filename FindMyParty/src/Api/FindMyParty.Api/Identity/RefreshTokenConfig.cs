using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FindMyParty.Api.Identity;

public class RefreshTokenConfig : IEntityTypeConfiguration<RefreshToken>
{
    public void Configure(EntityTypeBuilder<RefreshToken> t)
    {
        t.HasKey(x => x.Id);
        t.Property(x => x.TokenHash).HasMaxLength(64).IsRequired();
        t.HasIndex(x => x.TokenHash).IsUnique();
        t.HasIndex(x => x.FamilyId);
        // Rows written by a build before families existed (or by one rolled back to) get a family of their own.
        t.Property(x => x.FamilyId).HasDefaultValueSql("gen_random_uuid()");
        t.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}
