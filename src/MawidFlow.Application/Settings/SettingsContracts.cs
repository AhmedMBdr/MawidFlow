using MawidFlow.Domain.Enums;

namespace MawidFlow.Application.Settings;

/// <summary>
/// Authoritative snapshot of the singleton <c>BusinessSettings</c> row, including concurrency metadata.
/// </summary>
public sealed record BusinessSettingsSnapshot(
    string NameAr,
    string NameEn,
    string? LogoUrl,
    string PrimaryColor,
    string TimeZoneId,
    string DefaultLocale,
    string Currency,
    string WhatsAppNumber,
    int CancellationCutoffHours,
    TerminologyPreset TerminologyPreset,
    uint RowVersion,
    DateTime UpdatedAtUtc);

/// <summary>
/// Public white-label business configuration returned by <c>GET /api/public/settings</c>.
/// </summary>
public sealed record PublicSettingsResponse(
    string NameAr,
    string NameEn,
    string? LogoUrl,
    string PrimaryColor,
    string TimeZoneId,
    string DefaultLocale,
    string Currency,
    string WhatsAppNumber,
    int CancellationCutoffHours,
    TerminologyPreset TerminologyPreset);

/// <summary>
/// Full business settings returned to administrators by <c>GET</c> and <c>PUT /api/admin/settings</c>.
/// </summary>
public sealed record AdminSettingsResponse(
    string NameAr,
    string NameEn,
    string? LogoUrl,
    string PrimaryColor,
    string TimeZoneId,
    string DefaultLocale,
    string Currency,
    string WhatsAppNumber,
    int CancellationCutoffHours,
    TerminologyPreset TerminologyPreset,
    uint RowVersion,
    DateTime UpdatedAtUtc);

/// <summary>
/// Request payload for updating the singleton business settings via <c>PUT /api/admin/settings</c>.
/// </summary>
public sealed record UpdateBusinessSettingsRequest(
    string NameAr,
    string NameEn,
    string? LogoUrl,
    string PrimaryColor,
    string TimeZoneId,
    string DefaultLocale,
    string Currency,
    string WhatsAppNumber,
    int CancellationCutoffHours,
    TerminologyPreset TerminologyPreset,
    uint RowVersion);
