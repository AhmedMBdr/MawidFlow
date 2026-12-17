using MawidFlow.Application.Appointments;

namespace MawidFlow.Application.Customers;

/// <summary>
/// Full customer profile returned after update (<c>PUT /api/admin/customers/{id}</c>).
/// </summary>
public sealed record CustomerDto(
    Guid Id,
    string FullName,
    string PhoneNormalized,
    string? Email,
    string PreferredLocale,
    int NoShowCount,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc);

/// <summary>
/// Customer list row returned by <c>GET /api/admin/customers</c>.
/// </summary>
public sealed record CustomerListItemDto(
    Guid Id,
    string FullName,
    string PhoneNormalized,
    string? Email,
    string PreferredLocale,
    int NoShowCount);

/// <summary>
/// Paginated response returned by <c>GET /api/admin/customers</c>.
/// </summary>
public sealed record CustomerListResponse(
    IReadOnlyList<CustomerListItemDto> Items,
    int Page,
    int PageSize,
    int Total);

/// <summary>
/// Customer profile with appointment history returned by <c>GET /api/admin/customers/{id}</c>.
/// </summary>
public sealed record CustomerDetailDto(
    Guid Id,
    string FullName,
    string PhoneNormalized,
    string? Email,
    string PreferredLocale,
    int NoShowCount,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    IReadOnlyList<AppointmentSummaryDto> Appointments);

/// <summary>
/// Request payload for updating editable customer contact details (<c>PUT /api/admin/customers/{id}</c>).
/// </summary>
public sealed record UpdateCustomerRequest(
    string FullName,
    string? Email,
    string PreferredLocale);
