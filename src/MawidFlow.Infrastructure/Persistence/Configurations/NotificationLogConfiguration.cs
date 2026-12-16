using MawidFlow.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MawidFlow.Infrastructure.Persistence.Configurations;

public sealed class NotificationLogConfiguration : IEntityTypeConfiguration<NotificationLog>
{
    public void Configure(EntityTypeBuilder<NotificationLog> builder)
    {
        builder.ToTable("NotificationLogs", t =>
        {
            t.HasCheckConstraint("CK_NotificationLogs_Channel", "\"Channel\" IN ('Email', 'WhatsAppLink')");
            t.HasCheckConstraint("CK_NotificationLogs_TemplateKey", "\"TemplateKey\" IN ('BookingCreated', 'BookingConfirmed', 'BookingRescheduled', 'BookingCancelled', 'AppointmentReminder')");
            t.HasCheckConstraint("CK_NotificationLogs_Locale", "\"Locale\" IN ('ar', 'en')");
            t.HasCheckConstraint(
                "CK_NotificationLogs_ChannelStatus",
                "(\"Channel\" = 'Email' AND \"Status\" IN ('Pending', 'Sent', 'Failed', 'Suppressed') AND \"TemplateKey\" <> 'AppointmentReminder') OR (\"Channel\" = 'WhatsAppLink' AND \"Status\" IN ('Generated', 'Opened'))");
            t.HasCheckConstraint("CK_NotificationLogs_Attempts", "\"AttemptCount\" BETWEEN 0 AND 10");
            t.HasCheckConstraint("CK_NotificationLogs_SentAt", "\"Status\" <> 'Sent' OR \"SentAtUtc\" IS NOT NULL");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Channel).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(x => x.TemplateKey).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(x => x.Locale).HasMaxLength(2).IsRequired();
        builder.Property(x => x.Recipient).HasMaxLength(254).IsRequired();
        builder.Property(x => x.Subject).HasMaxLength(200);
        builder.Property(x => x.Body).IsRequired();
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(x => x.AttemptCount).HasDefaultValue((short)0).ValueGeneratedNever();
        builder.Property(x => x.LastError).HasMaxLength(1000);
        builder.Property(x => x.ProviderMessageId).HasMaxLength(100);
        builder.Property(x => x.CreatedAtUtc).HasDefaultValueSql("now()");

        builder.HasOne<Appointment>()
            .WithMany()
            .HasForeignKey(x => x.AppointmentId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne<Customer>()
            .WithMany()
            .HasForeignKey(x => x.CustomerId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(x => x.NextAttemptAtUtc)
            .HasFilter("\"Status\" = 'Pending'")
            .HasDatabaseName("IX_NotificationLogs_Due");

        builder.HasIndex(x => x.SentAtUtc)
            .HasFilter("\"Status\" = 'Sent'")
            .HasDatabaseName("IX_NotificationLogs_SentAtUtc");

        builder.HasIndex(x => new { x.Channel, x.Status, x.CreatedAtUtc })
            .IsDescending(false, false, true)
            .HasDatabaseName("IX_NotificationLogs_Channel_Status_CreatedAtUtc");

        builder.HasIndex(x => x.AppointmentId)
            .HasDatabaseName("IX_NotificationLogs_AppointmentId");

        builder.HasIndex(x => x.CustomerId)
            .HasDatabaseName("IX_NotificationLogs_CustomerId");
    }
}
