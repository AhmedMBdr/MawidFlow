using MawidFlow.Domain.Entities;
using MawidFlow.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MawidFlow.Infrastructure.Persistence.Configurations;

public sealed class BusinessSettingsConfiguration : IEntityTypeConfiguration<BusinessSettings>
{
    private static readonly DateTime SeedUpdatedAtUtc = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    public void Configure(EntityTypeBuilder<BusinessSettings> builder)
    {
        builder.ToTable("BusinessSettings", t =>
        {
            t.HasCheckConstraint("CK_BusinessSettings_Singleton", "\"Id\" = 1");
            t.HasCheckConstraint("CK_BusinessSettings_Names", "char_length(\"NameAr\") >= 2 AND char_length(\"NameEn\") >= 2");
            t.HasCheckConstraint("CK_BusinessSettings_LogoUrl", "\"LogoUrl\" IS NULL OR \"LogoUrl\" LIKE 'https://%'");
            t.HasCheckConstraint("CK_BusinessSettings_PrimaryColor", "\"PrimaryColor\" ~ '^#[0-9A-Fa-f]{6}$'");
            t.HasCheckConstraint("CK_BusinessSettings_DefaultLocale", "\"DefaultLocale\" IN ('ar', 'en')");
            t.HasCheckConstraint("CK_BusinessSettings_Currency", "\"Currency\" ~ '^[A-Z]{3}$'");
            t.HasCheckConstraint("CK_BusinessSettings_WhatsApp", "\"WhatsAppNumber\" ~ '^\\+[1-9][0-9]{7,14}$'");
            t.HasCheckConstraint("CK_BusinessSettings_Cutoff", "\"CancellationCutoffHours\" BETWEEN 0 AND 168");
            t.HasCheckConstraint("CK_BusinessSettings_Preset", "\"TerminologyPreset\" IN ('DoctorPatient', 'SpecialistClient', 'ConsultantGuest')");
        });

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();

        builder.Property(x => x.NameAr).HasMaxLength(100).IsRequired();
        builder.Property(x => x.NameEn).HasMaxLength(100).IsRequired();
        builder.Property(x => x.LogoUrl).HasMaxLength(500);
        builder.Property(x => x.PrimaryColor).HasColumnType("char(7)").IsRequired().HasDefaultValue("#0F766E").ValueGeneratedNever();
        builder.Property(x => x.TimeZoneId).HasMaxLength(64).IsRequired().HasDefaultValue("Africa/Cairo").ValueGeneratedNever();
        builder.Property(x => x.DefaultLocale).HasMaxLength(2).IsRequired().HasDefaultValue("ar").ValueGeneratedNever();
        builder.Property(x => x.Currency).HasColumnType("char(3)").IsRequired().HasDefaultValue("EGP").ValueGeneratedNever();
        builder.Property(x => x.WhatsAppNumber).HasMaxLength(16).IsRequired();
        builder.Property(x => x.CancellationCutoffHours).HasDefaultValue(12).ValueGeneratedNever();
        builder.Property(x => x.TerminologyPreset)
            .HasConversion<string>()
            .HasMaxLength(20)
            .IsRequired()
            .HasDefaultValue(TerminologyPreset.DoctorPatient)
            .ValueGeneratedNever();
        builder.Property(x => x.UpdatedAtUtc).HasDefaultValueSql("now()");
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasData(new BusinessSettings
        {
            Id = 1,
            NameAr = "عيادة موعد فلو",
            NameEn = "MawidFlow Clinic",
            LogoUrl = null,
            PrimaryColor = "#0F766E",
            TimeZoneId = "Africa/Cairo",
            DefaultLocale = "ar",
            Currency = "EGP",
            WhatsAppNumber = "+201000000000",
            CancellationCutoffHours = 12,
            TerminologyPreset = TerminologyPreset.DoctorPatient,
            UpdatedAtUtc = SeedUpdatedAtUtc
        });
    }
}
