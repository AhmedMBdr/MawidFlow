using MawidFlow.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MawidFlow.Infrastructure.Persistence.Configurations;

public sealed class ServiceConfiguration : IEntityTypeConfiguration<Service>
{
    public void Configure(EntityTypeBuilder<Service> builder)
    {
        builder.ToTable("Services", t =>
        {
            t.HasCheckConstraint("CK_Services_Names", "char_length(\"NameAr\") >= 2 AND char_length(\"NameEn\") >= 2");
            t.HasCheckConstraint("CK_Services_Duration", "\"DurationMinutes\" BETWEEN 5 AND 480");
            t.HasCheckConstraint("CK_Services_Buffer", "\"BufferMinutes\" BETWEEN 0 AND 120");
            t.HasCheckConstraint("CK_Services_Price", "\"Price\" >= 0");
            t.HasCheckConstraint("CK_Services_DisplayOrder", "\"DisplayOrder\" >= 0");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.NameAr).HasMaxLength(100).IsRequired();
        builder.Property(x => x.NameEn).HasMaxLength(100).IsRequired();
        builder.Property(x => x.DescriptionAr).HasMaxLength(500);
        builder.Property(x => x.DescriptionEn).HasMaxLength(500);
        builder.Property(x => x.BufferMinutes).HasDefaultValue(0).ValueGeneratedNever();
        builder.Property(x => x.Price).HasPrecision(10, 2);
        builder.Property(x => x.IsActive).HasDefaultValue(true).ValueGeneratedNever();
        builder.Property(x => x.DisplayOrder).HasDefaultValue(0).ValueGeneratedNever();
        builder.Property(x => x.CreatedAtUtc).HasDefaultValueSql("now()");

        builder.HasIndex(x => new { x.IsActive, x.DisplayOrder })
            .HasDatabaseName("IX_Services_IsActive_DisplayOrder");
    }
}
