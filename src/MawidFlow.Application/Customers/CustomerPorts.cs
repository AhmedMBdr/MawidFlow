using MawidFlow.Application.Appointments;

namespace MawidFlow.Application.Customers;

/// <summary>
/// Application service managing administrative customer directory queries and profile updates (<c>FR-042</c>).
/// </summary>
public interface ICustomerService
{
    Task<CustomerListResponse> ListAsync(string? search, int page = 1, int pageSize = 25, CancellationToken ct = default);
    Task<CustomerDetailDto> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<CustomerDto> UpdateAsync(Guid id, UpdateCustomerRequest request, CancellationToken ct = default);
}

/// <summary>
/// Persistence port backing <see cref="ICustomerService"/> operations.
/// </summary>
public interface ICustomerStore
{
    Task<CustomerListResponse> ListAsync(string? search, int page, int pageSize, CancellationToken ct = default);
    Task<CustomerDetailRecord?> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<CustomerDto?> UpdateAsync(Guid id, UpdateCustomerRequest request, DateTime nowUtc, CancellationToken ct = default);
}

/// <summary>
/// Unmasked customer detail record loaded from persistence prior to appointment projection.
/// </summary>
public sealed record CustomerDetailRecord(
    Guid Id,
    string FullName,
    string PhoneNormalized,
    string? Email,
    string PreferredLocale,
    int NoShowCount,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    IReadOnlyList<AppointmentSummaryRecord> Appointments);
