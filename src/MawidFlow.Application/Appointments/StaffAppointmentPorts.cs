using MawidFlow.Application.Scheduling;
using MawidFlow.Application.Settings;
using MawidFlow.Domain.Appointments;
using MawidFlow.Domain.Enums;

namespace MawidFlow.Application.Appointments;

/// <summary>
/// Application service querying available staff booking slots using staff scheduling rules (<c>FR-038</c>).
/// </summary>
public interface IAdminSlotService
{
    Task<PublicSlotsResponse> GetAdminSlotsAsync(
        Guid serviceId,
        Guid providerId,
        string date,
        Guid? excludeAppointmentId,
        CancellationToken ct = default);
}

/// <summary>
/// Application service orchestrating staff dashboard, appointment queries, walk-ins, rescheduling, transitions, notes, and payments.
/// </summary>
public interface IStaffAppointmentService
{
    Task<TodayDashboardResponse> GetTodayDashboardAsync(CancellationToken ct = default);
    Task<AppointmentListResponse> ListAsync(AdminAppointmentListQuery query, CancellationToken ct = default);
    Task<AppointmentDto> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<AppointmentDto> CreateWalkInAsync(CreateWalkInAppointmentRequest request, CancellationToken ct = default);
    Task<AppointmentDto> RescheduleAsync(Guid id, RescheduleAppointmentRequest request, CancellationToken ct = default);
    Task<AppointmentDto> TransitionAsync(Guid id, TransitionAppointmentRequest request, CancellationToken ct = default);
    Task<AppointmentDto> UpdateNotesAsync(Guid id, UpdateAppointmentNotesRequest request, CancellationToken ct = default);
    Task<AppointmentDto> UpdatePaymentAsync(Guid id, UpdateAppointmentPaymentRequest request, CancellationToken ct = default);
}

/// <summary>
/// Transactional persistence port backing <see cref="IAdminSlotService"/> and <see cref="IStaffAppointmentService"/>.
/// </summary>
public interface IStaffAppointmentStore
{
    Task<Guid?> FindAppointmentServiceIdAsync(Guid appointmentId, CancellationToken ct = default);

    Task<TodayDashboardData> GetTodayDashboardAsync(
        DateTime todayStartUtc,
        DateTime todayEndUtc,
        DateTime trailing30dStartUtc,
        DateTime trailing7dStartUtc,
        Guid? scopedProviderId,
        bool includeRevenueWeek,
        CancellationToken ct = default);

    Task<AppointmentListData> ListAsync(
        AdminAppointmentListQuery query,
        Guid? scopedProviderId,
        CancellationToken ct = default);

    Task<AppointmentDetailRecord?> GetByIdAsync(
        Guid id,
        Guid? scopedProviderId,
        CancellationToken ct = default);

    Task<WalkInCommitResult> CreateWalkInAttemptAsync(
        WalkInAttemptInput input,
        CancellationToken ct = default);

    Task<RescheduleCommitResult> RescheduleAsync(
        RescheduleAppointmentCommand command,
        CancellationToken ct = default);

    Task<TransitionCommitResult> TransitionAsync(
        TransitionAppointmentCommand command,
        CancellationToken ct = default);

    Task<AppointmentDetailRecord> UpdateNotesAsync(
        UpdateAppointmentNotesCommand command,
        CancellationToken ct = default);

    Task<AppointmentDetailRecord> UpdatePaymentAsync(
        UpdateAppointmentPaymentCommand command,
        CancellationToken ct = default);
}

/// <summary>
/// Unmasked appointment summary record loaded from persistence prior to role-scoped projection.
/// </summary>
public sealed record AppointmentSummaryRecord(
    Guid Id,
    string ReferenceCode,
    AppointmentStatus Status,
    PaymentStatus PaymentStatus,
    DateTime StartUtc,
    DateTime EndUtc,
    Guid ServiceId,
    string ServiceNameAr,
    string ServiceNameEn,
    Guid ProviderId,
    string ProviderNameAr,
    string ProviderNameEn,
    Guid CustomerId,
    string CustomerFullName,
    string CustomerPhoneNormalized,
    int CustomerNoShowCount,
    decimal PriceSnapshot,
    uint RowVersion);

/// <summary>
/// Unmasked appointment detail record loaded from persistence prior to role-scoped projection.
/// </summary>
public sealed record AppointmentDetailRecord(
    Guid Id,
    string ReferenceCode,
    AppointmentStatus Status,
    PaymentStatus PaymentStatus,
    DateTime StartUtc,
    DateTime EndUtc,
    DateTime BufferEndUtc,
    Guid ServiceId,
    string ServiceNameAr,
    string ServiceNameEn,
    int ServiceDurationMinutes,
    int ServiceBufferMinutes,
    Guid ProviderId,
    string ProviderNameAr,
    string ProviderNameEn,
    Guid CustomerId,
    string CustomerFullName,
    string CustomerPhoneNormalized,
    string? CustomerEmail,
    int CustomerNoShowCount,
    decimal PriceSnapshot,
    string? InternalNotes,
    string? CancellationReason,
    DateTime? CancelledAtUtc,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    uint RowVersion);

/// <summary>
/// Aggregated today dashboard query result returned by <see cref="IStaffAppointmentStore.GetTodayDashboardAsync"/>.
/// </summary>
public sealed record TodayDashboardData(
    IReadOnlyList<AppointmentSummaryRecord> Queue,
    int Completed30d,
    int NoShow30d,
    decimal? RevenueWeek);

/// <summary>
/// Paged appointment query result returned by <see cref="IStaffAppointmentStore.ListAsync"/>.
/// </summary>
public sealed record AppointmentListData(
    IReadOnlyList<AppointmentSummaryRecord> Items,
    int Total);

/// <summary>
/// Input command passed to <see cref="IStaffAppointmentStore.CreateWalkInAttemptAsync"/>.
/// </summary>
public sealed record WalkInAttemptInput(
    Guid ServiceId,
    Guid ProviderId,
    DateTime StartUtc,
    string ReferenceCode,
    Guid? CustomerId,
    string? CustomerFullName,
    string? CustomerPhoneNormalized,
    string? CustomerEmail,
    string? CustomerPreferredLocale,
    Guid CreatedByUserId,
    BusinessSettingsSnapshot Settings,
    TimeZoneInfo BusinessTimeZone,
    string ManageUrl,
    DateTime NowUtc);

/// <summary>
/// Committed walk-in booking details paired with any queued outbox email notification ID.
/// </summary>
public sealed record WalkInCommitResult(
    AppointmentDetailRecord Appointment,
    Guid? EmailNotificationId);

/// <summary>
/// Command passed to <see cref="IStaffAppointmentStore.RescheduleAsync"/>.
/// </summary>
public sealed record RescheduleAppointmentCommand(
    Guid AppointmentId,
    Guid ProviderId,
    DateTime StartUtc,
    uint RowVersion,
    BusinessSettingsSnapshot Settings,
    TimeZoneInfo BusinessTimeZone,
    string PublicBaseUrl,
    DateTime NowUtc);

/// <summary>
/// Committed reschedule details paired with any queued <c>BookingRescheduled</c> email notification ID.
/// </summary>
public sealed record RescheduleCommitResult(
    AppointmentDetailRecord Appointment,
    Guid? EmailNotificationId);

/// <summary>
/// Command passed to <see cref="IStaffAppointmentStore.TransitionAsync"/>.
/// </summary>
public sealed record TransitionAppointmentCommand(
    Guid AppointmentId,
    AppointmentStatus TargetStatus,
    string? Reason,
    uint RowVersion,
    AppointmentActor Actor,
    BusinessSettingsSnapshot Settings,
    TimeZoneInfo BusinessTimeZone,
    string PublicBaseUrl,
    int NoShowGraceMinutes,
    DateTime NowUtc);

/// <summary>
/// Committed transition details paired with any queued outbox email notification ID.
/// </summary>
public sealed record TransitionCommitResult(
    AppointmentDetailRecord Appointment,
    Guid? EmailNotificationId);

/// <summary>
/// Command passed to <see cref="IStaffAppointmentStore.UpdateNotesAsync"/>.
/// </summary>
public sealed record UpdateAppointmentNotesCommand(
    Guid AppointmentId,
    string? InternalNotes,
    uint RowVersion,
    Guid? ScopedProviderId,
    DateTime NowUtc);

/// <summary>
/// Command passed to <see cref="IStaffAppointmentStore.UpdatePaymentAsync"/>.
/// </summary>
public sealed record UpdateAppointmentPaymentCommand(
    Guid AppointmentId,
    PaymentStatus PaymentStatus,
    uint RowVersion,
    DateTime NowUtc);
