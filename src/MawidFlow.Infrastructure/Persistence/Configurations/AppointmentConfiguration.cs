using MawidFlow.Domain.Entities;
using MawidFlow.Domain.Enums;
using MawidFlow.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MawidFlow.Infrastructure.Persistence.Configurations;

public sealed class AppointmentConfiguration : IEntityTypeConfiguration<Appointment>
{
    public void Configure(EntityTypeBuilder<Appointment> builder)
    {
        builder.ToTable("Appointments", t =>
        {
            t.HasCheckConstraint("CK_Appointments_ReferenceCode", "\"ReferenceCode\" ~ '^MWF-[0-9]{4}-[0-9]{4}$'");
            t.HasCheckConstraint("CK_Appointments_TimeOrder", "\"EndUtc\" > \"StartUtc\" AND \"BufferEndUtc\" >= \"EndUtc\"");
            t.HasCheckConstraint("CK_Appointments_MaxSpan", "\"BufferEndUtc\" - \"StartUtc\" <= interval '10 hours'");
            t.HasCheckConstraint("CK_Appointments_Status", "\"Status\" IN ('Pending', 'Confirmed', 'CheckedIn', 'Completed', 'Cancelled', 'NoShow')");
            t.HasCheckConstraint("CK_Appointments_PaymentStatus", "\"PaymentStatus\" IN ('Unpaid', 'DepositPaid', 'PaidAtDesk')");
            t.HasCheckConstraint("CK_Appointments_Price", "\"PriceSnapshot\" >= 0");
            t.HasCheckConstraint("CK_Appointments_CancelledAt", "(\"Status\" = 'Cancelled') = (\"CancelledAtUtc\" IS NOT NULL)");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.ReferenceCode).HasMaxLength(13).IsRequired();
        builder.Property(x => x.Status)
            .HasConversion<string>()
            .HasMaxLength(16)
            .IsRequired()
            .HasDefaultValue(AppointmentStatus.Pending)
            .ValueGeneratedNever();
        builder.Property(x => x.PaymentStatus)
            .HasConversion<string>()
            .HasMaxLength(16)
            .IsRequired()
            .HasDefaultValue(PaymentStatus.Unpaid)
            .ValueGeneratedNever();
        builder.Property(x => x.PriceSnapshot).HasPrecision(10, 2);
        builder.Property(x => x.InternalNotes).HasMaxLength(4000);
        builder.Property(x => x.CancellationReason).HasMaxLength(500);
        builder.Property(x => x.CreatedAtUtc).HasDefaultValueSql("now()");
        builder.Property(x => x.UpdatedAtUtc).HasDefaultValueSql("now()");
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne<Customer>()
            .WithMany()
            .HasForeignKey(x => x.CustomerId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Provider>()
            .WithMany()
            .HasForeignKey(x => x.ProviderId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Service>()
            .WithMany()
            .HasForeignKey(x => x.ServiceId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(x => x.CreatedByUserId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasIndex(x => x.ReferenceCode)
            .IsUnique()
            .HasDatabaseName("UX_Appointments_ReferenceCode");

        builder.HasIndex(x => new { x.ProviderId, x.StartUtc })
            .HasDatabaseName("IX_Appointments_ProviderId_StartUtc");

        builder.HasIndex(x => new { x.StartUtc, x.Status })
            .HasDatabaseName("IX_Appointments_StartUtc_Status");

        builder.HasIndex(x => new { x.CustomerId, x.StartUtc })
            .IsDescending(false, true)
            .HasDatabaseName("IX_Appointments_CustomerId_StartUtc");

        builder.HasIndex(x => x.ServiceId)
            .HasDatabaseName("IX_Appointments_ServiceId");
    }
}
