namespace MawidFlow.Application.Catalog;

internal interface IServiceWriteRequest
{
    string NameAr { get; }
    string NameEn { get; }
    string? DescriptionAr { get; }
    string? DescriptionEn { get; }
    int DurationMinutes { get; }
    int BufferMinutes { get; }
    decimal Price { get; }
    bool IsActive { get; }
    int DisplayOrder { get; }
}

/// <summary>
/// Public catalog representation of an active bookable service returned by <c>GET /api/public/services</c>.
/// </summary>
/// <param name="Id">Unique service identifier.</param>
/// <param name="NameAr">Arabic service name.</param>
/// <param name="NameEn">English service name.</param>
/// <param name="DescriptionAr">Optional Arabic description.</param>
/// <param name="DescriptionEn">Optional English description.</param>
/// <param name="DurationMinutes">Appointment duration in minutes.</param>
/// <param name="Price">Listed price in business currency.</param>
public sealed record PublicServiceResponse(
    Guid Id,
    string NameAr,
    string NameEn,
    string? DescriptionAr,
    string? DescriptionEn,
    int DurationMinutes,
    decimal Price);

/// <summary>
/// Administrative representation of a service returned by <c>/api/admin/services</c> endpoints.
/// </summary>
/// <param name="Id">Unique service identifier.</param>
/// <param name="NameAr">Arabic service name.</param>
/// <param name="NameEn">English service name.</param>
/// <param name="DescriptionAr">Optional Arabic description.</param>
/// <param name="DescriptionEn">Optional English description.</param>
/// <param name="DurationMinutes">Appointment duration in minutes.</param>
/// <param name="BufferMinutes">Post-appointment buffer in minutes.</param>
/// <param name="Price">Listed price in business currency.</param>
/// <param name="IsActive">Whether the service is currently active.</param>
/// <param name="DisplayOrder">Display ordering priority (ascending).</param>
/// <param name="CreatedAtUtc">UTC creation timestamp.</param>
public sealed record AdminServiceResponse(
    Guid Id,
    string NameAr,
    string NameEn,
    string? DescriptionAr,
    string? DescriptionEn,
    int DurationMinutes,
    int BufferMinutes,
    decimal Price,
    bool IsActive,
    int DisplayOrder,
    DateTime CreatedAtUtc);

/// <summary>
/// Request payload for creating a new service via <c>POST /api/admin/services</c>.
/// </summary>
/// <param name="NameAr">Arabic service name (2–100 characters after trimming).</param>
/// <param name="NameEn">English service name (2–100 characters after trimming).</param>
/// <param name="DescriptionAr">Optional Arabic description (up to 500 characters).</param>
/// <param name="DescriptionEn">Optional English description (up to 500 characters).</param>
/// <param name="DurationMinutes">Duration in minutes (5–480).</param>
/// <param name="BufferMinutes">Buffer duration in minutes (0–120).</param>
/// <param name="Price">Listed price (0–99999999.99, max 2 decimal places).</param>
/// <param name="IsActive">Whether the service is active.</param>
/// <param name="DisplayOrder">Non-negative display ordering value.</param>
public sealed record CreateServiceRequest(
    string NameAr,
    string NameEn,
    string? DescriptionAr,
    string? DescriptionEn,
    int DurationMinutes,
    int BufferMinutes,
    decimal Price,
    bool IsActive,
    int DisplayOrder) : IServiceWriteRequest;

/// <summary>
/// Request payload for updating an existing service via <c>PUT /api/admin/services/{id}</c>.
/// </summary>
/// <param name="NameAr">Arabic service name (2–100 characters after trimming).</param>
/// <param name="NameEn">English service name (2–100 characters after trimming).</param>
/// <param name="DescriptionAr">Optional Arabic description (up to 500 characters).</param>
/// <param name="DescriptionEn">Optional English description (up to 500 characters).</param>
/// <param name="DurationMinutes">Duration in minutes (5–480).</param>
/// <param name="BufferMinutes">Buffer duration in minutes (0–120).</param>
/// <param name="Price">Listed price (0–99999999.99, max 2 decimal places).</param>
/// <param name="IsActive">Whether the service is active.</param>
/// <param name="DisplayOrder">Non-negative display ordering value.</param>
public sealed record UpdateServiceRequest(
    string NameAr,
    string NameEn,
    string? DescriptionAr,
    string? DescriptionEn,
    int DurationMinutes,
    int BufferMinutes,
    decimal Price,
    bool IsActive,
    int DisplayOrder) : IServiceWriteRequest;

internal interface IProviderWriteRequest
{
    string NameAr { get; }
    string NameEn { get; }
    string? SpecialtyAr { get; }
    string? SpecialtyEn { get; }
    bool IsActive { get; }
    int DisplayOrder { get; }
    Guid? UserId { get; }
}

/// <summary>
/// Public catalog representation of an active provider returned by <c>GET /api/public/services/{serviceId}/providers</c>.
/// </summary>
/// <param name="Id">Unique provider identifier.</param>
/// <param name="NameAr">Arabic provider name.</param>
/// <param name="NameEn">English provider name.</param>
/// <param name="SpecialtyAr">Optional Arabic specialty label.</param>
/// <param name="SpecialtyEn">Optional English specialty label.</param>
public sealed record PublicProviderResponse(
    Guid Id,
    string NameAr,
    string NameEn,
    string? SpecialtyAr,
    string? SpecialtyEn);

/// <summary>
/// Administrative representation of a provider returned by <c>/api/admin/providers</c> endpoints.
/// </summary>
/// <param name="Id">Unique provider identifier.</param>
/// <param name="UserId">Optional linked staff user identifier.</param>
/// <param name="NameAr">Arabic provider name.</param>
/// <param name="NameEn">English provider name.</param>
/// <param name="SpecialtyAr">Optional Arabic specialty label.</param>
/// <param name="SpecialtyEn">Optional English specialty label.</param>
/// <param name="IsActive">Whether the provider is currently active.</param>
/// <param name="DisplayOrder">Display ordering priority (ascending).</param>
/// <param name="ServiceIds">Identifiers of services assigned to this provider.</param>
/// <param name="CreatedAtUtc">UTC creation timestamp.</param>
public sealed record AdminProviderResponse(
    Guid Id,
    Guid? UserId,
    string NameAr,
    string NameEn,
    string? SpecialtyAr,
    string? SpecialtyEn,
    bool IsActive,
    int DisplayOrder,
    IReadOnlyList<Guid> ServiceIds,
    DateTime CreatedAtUtc);

/// <summary>
/// Request payload for creating a new provider via <c>POST /api/admin/providers</c>.
/// </summary>
/// <param name="NameAr">Arabic provider name (2–100 characters after trimming).</param>
/// <param name="NameEn">English provider name (2–100 characters after trimming).</param>
/// <param name="SpecialtyAr">Optional Arabic specialty (up to 100 characters).</param>
/// <param name="SpecialtyEn">Optional English specialty (up to 100 characters).</param>
/// <param name="IsActive">Whether the provider is active.</param>
/// <param name="DisplayOrder">Non-negative display ordering value.</param>
/// <param name="UserId">Optional staff user identifier with the Provider role.</param>
public sealed record CreateProviderRequest(
    string NameAr,
    string NameEn,
    string? SpecialtyAr,
    string? SpecialtyEn,
    bool IsActive,
    int DisplayOrder,
    Guid? UserId) : IProviderWriteRequest;

/// <summary>
/// Request payload for updating an existing provider via <c>PUT /api/admin/providers/{id}</c>.
/// </summary>
/// <param name="NameAr">Arabic provider name (2–100 characters after trimming).</param>
/// <param name="NameEn">English provider name (2–100 characters after trimming).</param>
/// <param name="SpecialtyAr">Optional Arabic specialty (up to 100 characters).</param>
/// <param name="SpecialtyEn">Optional English specialty (up to 100 characters).</param>
/// <param name="IsActive">Whether the provider is active.</param>
/// <param name="DisplayOrder">Non-negative display ordering value.</param>
/// <param name="UserId">Optional staff user identifier with the Provider role (null unlinks).</param>
public sealed record UpdateProviderRequest(
    string NameAr,
    string NameEn,
    string? SpecialtyAr,
    string? SpecialtyEn,
    bool IsActive,
    int DisplayOrder,
    Guid? UserId) : IProviderWriteRequest;

/// <summary>
/// Request payload for replacing all service assignments of a provider via <c>PUT /api/admin/providers/{id}/services</c>.
/// </summary>
/// <param name="ServiceIds">Complete set of service identifiers to assign (empty unlinks all services).</param>
public sealed record ReplaceProviderServicesRequest(
    IReadOnlyList<Guid> ServiceIds);

/// <summary>
/// Single working-hour shift interval in 24-hour <c>HH:mm</c> format (business-local time).
/// </summary>
/// <param name="StartTime">Shift start time in <c>HH:mm</c> format.</param>
/// <param name="EndTime">Shift end time in <c>HH:mm</c> format (strictly after <paramref name="StartTime"/>).</param>
public sealed record WorkingHourIntervalDto(
    string StartTime,
    string EndTime);

/// <summary>
/// Working-hour intervals for a single day of the week (<c>0</c> = Sunday through <c>6</c> = Saturday).
/// </summary>
/// <param name="DayOfWeek">Day of week index (<c>0</c> = Sunday .. <c>6</c> = Saturday).</param>
/// <param name="Intervals">Zero to four non-overlapping shift intervals sorted by <c>StartTime</c>.</param>
public sealed record WorkingHourDayDto(
    int DayOfWeek,
    IReadOnlyList<WorkingHourIntervalDto> Intervals);

/// <summary>
/// Full 7-day weekly working-hours schedule for a provider (always days <c>0..6</c>, intervals sorted by <c>StartTime</c>).
/// </summary>
/// <param name="Days">Ordered list of 7 weekday schedules (<c>0..6</c>).</param>
public sealed record WorkingHoursResponse(
    IReadOnlyList<WorkingHourDayDto> Days);

/// <summary>
/// Request payload for atomically replacing a provider's weekly working hours via <c>PUT /api/admin/providers/{id}/working-hours</c>.
/// </summary>
/// <param name="Days">Day schedules to persist; omitted days have no working intervals.</param>
public sealed record UpdateWorkingHoursRequest(
    IReadOnlyList<WorkingHourDayDto> Days);

/// <summary>
/// Representation of a provider-specific or clinic-wide blocked time slot returned by <c>/api/admin/blocked-slots</c>.
/// </summary>
/// <param name="Id">Unique blocked-slot identifier.</param>
/// <param name="ProviderId">Target provider identifier, or <c>null</c> for a clinic-wide block.</param>
/// <param name="StartUtc">UTC start instant.</param>
/// <param name="EndUtc">UTC end instant.</param>
/// <param name="Reason">Optional human-readable reason.</param>
public sealed record BlockedSlotResponse(
    Guid Id,
    Guid? ProviderId,
    DateTime StartUtc,
    DateTime EndUtc,
    string? Reason);

/// <summary>
/// Request payload for creating a blocked time slot via <c>POST /api/admin/blocked-slots</c>.
/// </summary>
/// <param name="ProviderId">Optional provider identifier; <c>null</c> creates a clinic-wide block.</param>
/// <param name="StartLocal">Business-local start date-time in <c>YYYY-MM-DDTHH:mm</c> format.</param>
/// <param name="EndLocal">Business-local end date-time in <c>YYYY-MM-DDTHH:mm</c> format.</param>
/// <param name="Reason">Optional reason (up to 200 characters after trimming).</param>
public sealed record CreateBlockedSlotRequest(
    Guid? ProviderId,
    string StartLocal,
    string EndLocal,
    string? Reason);
