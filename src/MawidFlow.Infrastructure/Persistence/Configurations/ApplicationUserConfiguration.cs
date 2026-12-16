using MawidFlow.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MawidFlow.Infrastructure.Persistence.Configurations;

public sealed class ApplicationUserConfiguration : IEntityTypeConfiguration<ApplicationUser>
{
    public void Configure(EntityTypeBuilder<ApplicationUser> builder)
    {
        builder.ToTable("ApplicationUsers", t =>
            t.HasCheckConstraint("CK_ApplicationUsers_AccessFailedCount", "\"AccessFailedCount\" >= 0"));

        builder.Property(u => u.EmailConfirmed).HasDefaultValue(false).ValueGeneratedNever();
        builder.Property(u => u.PhoneNumberConfirmed).HasDefaultValue(false).ValueGeneratedNever();
        builder.Property(u => u.TwoFactorEnabled).HasDefaultValue(false).ValueGeneratedNever();
        builder.Property(u => u.LockoutEnabled).HasDefaultValue(true).ValueGeneratedNever();
        builder.Property(u => u.AccessFailedCount).HasDefaultValue(0).ValueGeneratedNever();
        builder.Property(u => u.FullName).HasMaxLength(100).IsRequired();
        builder.Property(u => u.IsActive).HasDefaultValue(true).ValueGeneratedNever();
        builder.Property(u => u.CreatedAtUtc).HasDefaultValueSql("now()");
    }
}
