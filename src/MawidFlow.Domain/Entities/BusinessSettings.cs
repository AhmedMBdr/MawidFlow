using MawidFlow.Domain.Enums;

namespace MawidFlow.Domain.Entities;

public class BusinessSettings
{
    public int Id { get; set; } = 1;
    public string NameAr { get; set; } = string.Empty;
    public string NameEn { get; set; } = string.Empty;
    public string? LogoUrl { get; set; }
    public string PrimaryColor { get; set; } = "#0F766E";
    public string TimeZoneId { get; set; } = "Africa/Cairo";
    public string DefaultLocale { get; set; } = "ar";
    public string Currency { get; set; } = "EGP";
    public string WhatsAppNumber { get; set; } = string.Empty;
    public int CancellationCutoffHours { get; set; } = 12;
    public TerminologyPreset TerminologyPreset { get; set; } = TerminologyPreset.DoctorPatient;
    public DateTime UpdatedAtUtc { get; set; }
    public uint RowVersion { get; set; }
}
