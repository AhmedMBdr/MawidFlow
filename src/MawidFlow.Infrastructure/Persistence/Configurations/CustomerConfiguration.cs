using MawidFlow.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MawidFlow.Infrastructure.Persistence.Configurations;

public sealed class CustomerConfiguration : IEntityTypeConfiguration<Customer>
{
    public void Configure(EntityTypeBuilder<Customer> builder)
    {
        builder.ToTable("Customers", t =>
        {
            t.HasCheckConstraint("CK_Customers_FullName", "char_length(\"FullName\") >= 2");
            t.HasCheckConstraint("CK_Customers_Phone", "\"PhoneNormalized\" ~ '^\\+[1-9][0-9]{7,14}$'");
            t.HasCheckConstraint("CK_Customers_Locale", "\"PreferredLocale\" IN ('ar', 'en')");
            t.HasCheckConstraint("CK_Customers_NoShowCount", "\"NoShowCount\" >= 0");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.FullName).HasMaxLength(100).IsRequired();
        builder.Property(x => x.PhoneNormalized).HasMaxLength(16).IsRequired();
        builder.Property(x => x.Email).HasMaxLength(254);
        builder.Property(x => x.PreferredLocale).HasMaxLength(2).IsRequired().HasDefaultValue("ar").ValueGeneratedNever();
        builder.Property(x => x.NoShowCount).HasDefaultValue(0).ValueGeneratedNever();
        builder.Property(x => x.CreatedAtUtc).HasDefaultValueSql("now()");
        builder.Property(x => x.UpdatedAtUtc).HasDefaultValueSql("now()");

        builder.HasIndex(x => x.PhoneNormalized)
            .IsUnique()
            .HasDatabaseName("UX_Customers_PhoneNormalized");
    }
}
