using MawidFlow.Application.Scheduling;
using MawidFlow.Application.Settings;
using MawidFlow.Domain.Entities;
using MawidFlow.Domain.Enums;

namespace MawidFlow.Application.Booking;

/// <summary>
/// Resettable short-lived store for <c>Idempotency-Key</c> responses on public booking creation.
/// </summary>
public interface IBookingIdempotencyStore
{
    bool TryGet(string key, out CreatePublicBookingResponse? response);
    void Set(string key, CreatePublicBookingResponse response);
    void Clear();
}

/// <summary>
/// Resettable per-reference-code lockout store protecting public booking lookup and self-cancel endpoints.
/// </summary>
public interface IManageLookupLockoutStore
{
    bool TryGetLockoutRemaining(string normalizedReferenceCode, out TimeSpan remaining);
    void RecordFailure(string normalizedReferenceCode);
    void Reset(string normalizedReferenceCode);
    void Clear();
}

/// <summary>
/// Transactional persistence port for public booking creation, lookup, and self-cancellation.
/// </summary>
public interface IPublicBookingStore
{
    Task<PublicBookingCommitResult> CreatePublicBookingAttemptAsync(PublicBookingAttemptInput input, CancellationToken ct = default);
    Task<PublicBookingLookupRecord?> FindForLookupAsync(string normalizedReferenceCode, CancellationToken ct = default);
    Task<PublicCancelCommitResult?> CancelPublicBookingAsync(PublicCancelCommand command, CancellationToken ct = default);
}

/// <summary>
/// Read-only persistence port loading provider/service schedules for alternative slot ranking on <c>409 slot-conflict</c>.
/// </summary>
public interface IAlternativeSlotDataStore
{
    Task<AlternativeSlotScheduleData?> LoadForAlternativesAsync(
        Guid serviceId,
        Guid requestedProviderId,
        short dayOfWeek,
        DateTime windowStartUtc,
        DateTime windowEndUtc,
        bool allowInactiveService = false,
        CancellationToken ct = default);
}

/// <summary>
/// Input command passed to <see cref="IPublicBookingStore.CreatePublicBookingAttemptAsync"/> for a single booking transaction attempt.
/// </summary>
public sealed record PublicBookingAttemptInput(
    Guid ServiceId,
    Guid ProviderId,
    DateTime StartUtc,
    string ReferenceCode,
    string CustomerFullName,
    string CustomerPhoneNormalized,
    string? CustomerEmail,
    string CustomerPreferredLocale,
    BusinessSettingsSnapshot Settings,
    TimeZoneInfo BusinessTimeZone,
    string ManageUrl,
    DateTime NowUtc);

/// <summary>
/// Committed booking details returned by <see cref="IPublicBookingStore.CreatePublicBookingAttemptAsync"/>.
/// </summary>
public sealed record PublicBookingCommitResult(
    string ReferenceCode,
    AppointmentStatus Status,
    DateTime StartUtc,
    DateTime EndUtc,
    string ServiceNameAr,
    string ServiceNameEn,
    string ProviderNameAr,
    string ProviderNameEn,
    decimal Price,
    Guid? EmailNotificationId);

/// <summary>
/// Read projection returned by <see cref="IPublicBookingStore.FindForLookupAsync"/> before last-4 verification and masking.
/// </summary>
public sealed record PublicBookingLookupRecord(
    string ReferenceCode,
    AppointmentStatus Status,
    DateTime StartUtc,
    DateTime EndUtc,
    string ServiceNameAr,
    string ServiceNameEn,
    string ProviderNameAr,
    string ProviderNameEn,
    decimal Price,
    string CustomerPhoneNormalized);

/// <summary>
/// Input command passed to <see cref="IPublicBookingStore.CancelPublicBookingAsync"/>.
/// </summary>
public sealed record PublicCancelCommand(
    string NormalizedReferenceCode,
    string PhoneLast4,
    string? Reason,
    BusinessSettingsSnapshot Settings,
    string ManageUrl,
    DateTime NowUtc);

/// <summary>
/// Committed self-cancellation result returned by <see cref="IPublicBookingStore.CancelPublicBookingAsync"/>.
/// </summary>
public sealed record PublicCancelCommitResult(
    string ReferenceCode,
    AppointmentStatus Status,
    DateTime CancelledAtUtc,
    Guid? EmailNotificationId);

/// <summary>
/// Batch-loaded schedule data used to compute ordered alternative slots after a slot conflict.
/// </summary>
public sealed record AlternativeSlotScheduleData(
    int ServiceDurationMinutes,
    int ServiceBufferMinutes,
    IReadOnlyList<AlternativeProviderSchedule> Providers,
    IReadOnlyList<BlockedTimeSlot> BlockedSlots);

/// <summary>
/// Working-hour and existing-appointment schedule for a single active provider linked to the requested service.
/// </summary>
public sealed record AlternativeProviderSchedule(
    Guid ProviderId,
    string NameAr,
    string NameEn,
    IReadOnlyList<WorkingHour> WorkingHours,
    IReadOnlyList<ExistingAppointmentSlot> ExistingAppointments);
