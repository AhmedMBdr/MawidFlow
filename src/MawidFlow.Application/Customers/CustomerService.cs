using MawidFlow.Application.Appointments;
using MawidFlow.Application.Identity;
using MawidFlow.Domain.Common;

namespace MawidFlow.Application.Customers;

/// <summary>
/// Application service orchestrating customer directory searches, detail lookups, and profile updates (<c>FR-042</c>).
/// </summary>
public sealed class CustomerService(
    ICustomerStore store,
    TimeProvider timeProvider) : ICustomerService
{
    public async Task<CustomerListResponse> ListAsync(
        string? search,
        int page = 1,
        int pageSize = 25,
        CancellationToken ct = default)
    {
        var errors = new Dictionary<string, string[]>();

        if (page < 1)
        {
            errors["page"] = ["PAGE_INVALID"];
        }

        if (pageSize is < 1 or > 100)
        {
            errors["pageSize"] = ["RANGE_1_100"];
        }

        if (search is { Length: > 100 })
        {
            errors["search"] = ["LENGTH_MAX_100"];
        }

        if (errors.Count > 0)
        {
            throw new DomainException(DomainErrors.ValidationFailed(errors));
        }

        var normalizedSearch = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
        return await store.ListAsync(normalizedSearch, page, pageSize, ct);
    }

    public async Task<CustomerDetailDto> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        var record = await store.GetByIdAsync(id, ct)
            ?? throw new DomainException(DomainErrors.NotFound());

        var appointments = new AppointmentSummaryDto[record.Appointments.Count];
        for (var i = 0; i < record.Appointments.Count; i++)
        {
            appointments[i] = StaffAppointmentProjector.ProjectSummary(record.Appointments[i], StaffRoles.Admin);
        }

        return new CustomerDetailDto(
            record.Id,
            record.FullName,
            record.PhoneNormalized,
            record.Email,
            record.PreferredLocale,
            record.NoShowCount,
            record.CreatedAtUtc,
            record.UpdatedAtUtc,
            appointments);
    }

    public async Task<CustomerDto> UpdateAsync(
        Guid id,
        UpdateCustomerRequest request,
        CancellationToken ct = default)
    {
        var normalizedRequest = new UpdateCustomerRequest(
            request.FullName.Trim(),
            string.IsNullOrWhiteSpace(request.Email) ? null : request.Email.Trim(),
            request.PreferredLocale);

        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        return await store.UpdateAsync(id, normalizedRequest, nowUtc, ct)
            ?? throw new DomainException(DomainErrors.NotFound());
    }
}
