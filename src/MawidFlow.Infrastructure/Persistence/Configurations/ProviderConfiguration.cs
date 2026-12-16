using MawidFlow.Domain.Entities;
using MawidFlow.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MawidFlow.Infrastructure.Persistence.Configurations;

public sealed class ProviderConfiguration : IEntityTypeConfiguration<Provider>
{
    public void Configure(EntityTypeBuilder<Provider> builder)
    {
        builder.ToTable("Providers", t =>
        {
            t.HasCheckConstraint("CK_Providers_Names", "char_length(\"NameAr\") >= 2 AND char_length(\"NameEn\") >= 2");
            t.HasCheckConstraint("CK_Providers_DisplayOrder", "\"DisplayOrder\" >= 0");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.NameAr).HasMaxLength(100).IsRequired();
        builder.Property(x => x.NameEn).HasMaxLength(100).IsRequired();
        builder.Property(x => x.SpecialtyAr).HasMaxLength(100);
        builder.Property(x => x.SpecialtyEn).HasMaxLength(100);
        builder.Property(x => x.IsActive).HasDefaultValue(true).ValueGeneratedNever();
        builder.Property(x => x.DisplayOrder).HasDefaultValue(0).ValueGeneratedNever();
        builder.Property(x => x.CreatedAtUtc).HasDefaultValueSql("now()");

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasIndex(x => x.UserId)
            .IsUnique()
            .HasFilter("\"UserId\" IS NOT NULL")
            .HasDatabaseName("UX_Providers_UserId");

        builder.HasIndex(x => new { x.IsActive, x.DisplayOrder })
            .HasDatabaseName("IX_Providers_IsActive_DisplayOrder");
    }
}
