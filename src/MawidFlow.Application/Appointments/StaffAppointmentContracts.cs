using System.Text.Json.Serialization;
using MawidFlow.Domain.Enums;

namespace MawidFlow.Application.Appointments;

/// <summary>
/// Compact service summary embedded inside <see cref="AppointmentDto"/>.
/// </summary>
public sealed record AppointmentServiceSummaryDto(
    Guid Id,
    string NameAr,
    string NameEn,
    int DurationMinutes,
    int BufferMinutes);

/// <summary>
/// Compact provider summary embedded inside <see cref="AppointmentDto"/>.
/// </summary>
public sealed record AppointmentProviderSummaryDto(
    Guid Id,
    string NameAr,
    string NameEn);

/// <summary>
/// Customer summary embedded inside <see cref="AppointmentDto"/>, with phone masked and email omitted for <c>Provider</c> callers.
/// </summary>
public sealed record AppointmentCustomerDto(
    Guid Id,
    string FullName,
    string Phone,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Email,
    int NoShowCount);

/// <summary>
/// Role-scoped appointment summary row returned by the today dashboard, appointment list, and customer history endpoints.
/// </summary>
public sealed record AppointmentSummaryDto(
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
    string CustomerPhone,
    int CustomerNoShowCount,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] decimal? PriceSnapshot,
    uint RowVersion);

/// <summary>
/// Role-scoped full appointment detail returned by detail and mutation endpoints.
/// </summary>
public sealed record AppointmentDto(
    Guid Id,
    string ReferenceCode,
    AppointmentStatus Status,
    PaymentStatus PaymentStatus,
    DateTime StartUtc,
    DateTime EndUtc,
    DateTime BufferEndUtc,
    AppointmentServiceSummaryDto Service,
    AppointmentProviderSummaryDto Provider,
    AppointmentCustomerDto Customer,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] decimal? PriceSnapshot,
    string? InternalNotes,
    string? CancellationReason,
    DateTime? CancelledAtUtc,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    uint RowVersion);

/// <summary>
/// Paginated response returned by <c>GET /api/admin/appointments</c>.
/// </summary>
public sealed record AppointmentListResponse(
    IReadOnlyList<AppointmentSummaryDto> Items,
    int Page,
    int PageSize,
    int Total);

/// <summary>
/// Today's operational queue KPIs; revenue fields are serialized for <c>Admin</c> callers only.
/// </summary>
public sealed record DashboardKpisDto(
    int Total,
    IReadOnlyDictionary<string, int> ByStatus,
    decimal NoShowRate30d,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] decimal? RevenueToday,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] decimal? RevenueWeek);

/// <summary>
/// Response payload returned by <c>GET /api/admin/dashboard/today</c>.
/// </summary>
public sealed record TodayDashboardResponse(
    string Date,
    string TimeZoneId,
    IReadOnlyList<AppointmentSummaryDto> Queue,
    DashboardKpisDto Kpis);

/// <summary>
/// Inline customer creation input supplied when creating a walk-in appointment for a new customer.
/// </summary>
public sealed record WalkInCustomerInput(
    string FullName,
    string PhoneCountryCode,
    string PhoneNational,
    string? Email,
    string PreferredLocale);

/// <summary>
/// Request payload for creating a walk-in or phone appointment (<c>POST /api/admin/appointments</c>).
/// </summary>
public sealed record CreateWalkInAppointmentRequest(
    Guid ServiceId,
    Guid ProviderId,
    DateTime StartUtc,
    Guid? CustomerId,
    WalkInCustomerInput? Customer);

/// <summary>
/// Request payload for rescheduling an appointment (<c>PUT /api/admin/appointments/{id}/schedule</c>).
/// </summary>
public sealed record RescheduleAppointmentRequest(
    DateTime StartUtc,
    Guid ProviderId,
    uint RowVersion);

/// <summary>
/// Request payload for transitioning an appointment's lifecycle status (<c>POST /api/admin/appointments/{id}/transitions</c>).
/// </summary>
public sealed record TransitionAppointmentRequest(
    AppointmentStatus TargetStatus,
    string? Reason,
    uint RowVersion);

/// <summary>
/// Request payload for updating plain-text clinical/internal notes (<c>PATCH /api/admin/appointments/{id}/notes</c>).
/// </summary>
public sealed record UpdateAppointmentNotesRequest(
    string? InternalNotes,
    uint RowVersion);

/// <summary>
/// Request payload for manually updating an appointment's payment status (<c>PATCH /api/admin/appointments/{id}/payment</c>).
/// </summary>
public sealed record UpdateAppointmentPaymentRequest(
    PaymentStatus PaymentStatus,
    uint RowVersion);

/// <summary>
/// Query filters and pagination parameters for <c>GET /api/admin/appointments</c>.
/// </summary>
public sealed record AdminAppointmentListQuery(
    DateTime? FromUtc,
    DateTime? ToUtc,
    Guid? ProviderId,
    AppointmentStatus? Status,
    string? Search,
    int Page = 1,
    int PageSize = 25);
