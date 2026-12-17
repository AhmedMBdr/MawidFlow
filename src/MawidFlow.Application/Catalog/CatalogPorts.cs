using MawidFlow.Domain.Entities;

namespace MawidFlow.Application.Catalog;

/// <summary>
/// Persistence port for catalog services.
/// </summary>
public interface IServiceStore
{
    Task<IReadOnlyList<PublicServiceResponse>> GetPublicAsync(CancellationToken ct = default);
    Task<IReadOnlyList<AdminServiceResponse>> GetAllAsync(CancellationToken ct = default);
    Task<AdminServiceResponse> CreateAsync(CreateServiceRequest request, CancellationToken ct = default);
    Task<AdminServiceResponse?> UpdateAsync(Guid id, UpdateServiceRequest request, CancellationToken ct = default);
}

/// <summary>
/// Application service for public and administrative service catalog operations.
/// </summary>
public interface IServiceCatalogService
{
    Task<IReadOnlyList<PublicServiceResponse>> GetPublicServicesAsync(CancellationToken ct = default);
    Task<IReadOnlyList<AdminServiceResponse>> GetAdminServicesAsync(CancellationToken ct = default);
    Task<AdminServiceResponse> CreateAsync(CreateServiceRequest request, CancellationToken ct = default);
    Task<AdminServiceResponse> UpdateAsync(Guid id, UpdateServiceRequest request, CancellationToken ct = default);
}

/// <summary>
/// Persistence port for catalog providers and their service assignments.
/// </summary>
public interface IProviderStore
{
    Task<IReadOnlyList<PublicProviderResponse>?> GetPublicByServiceAsync(Guid serviceId, CancellationToken ct = default);
    Task<IReadOnlyList<AdminProviderResponse>> GetAllAdminAsync(CancellationToken ct = default);
    Task<AdminProviderResponse> CreateAsync(CreateProviderRequest request, CancellationToken ct = default);
    Task<AdminProviderResponse?> UpdateAsync(Guid id, UpdateProviderRequest request, CancellationToken ct = default);
    Task<AdminProviderResponse?> ReplaceServicesAsync(Guid providerId, IReadOnlyList<Guid> serviceIds, CancellationToken ct = default);
}

/// <summary>
/// Application service for public and administrative provider catalog operations.
/// </summary>
public interface IProviderCatalogService
{
    Task<IReadOnlyList<PublicProviderResponse>> GetPublicByServiceAsync(Guid serviceId, CancellationToken ct = default);
    Task<IReadOnlyList<AdminProviderResponse>> GetAdminProvidersAsync(CancellationToken ct = default);
    Task<AdminProviderResponse> CreateAsync(CreateProviderRequest request, CancellationToken ct = default);
    Task<AdminProviderResponse> UpdateAsync(Guid id, UpdateProviderRequest request, CancellationToken ct = default);
    Task<AdminProviderResponse> ReplaceServicesAsync(Guid providerId, ReplaceProviderServicesRequest request, CancellationToken ct = default);
}

/// <summary>
/// Persistence port for provider weekly working-hours schedules.
/// </summary>
public interface IWorkingHoursStore
{
    Task<IReadOnlyList<WorkingHour>?> GetByProviderAsync(Guid providerId, CancellationToken ct = default);
    Task<bool> ReplaceWeekAsync(Guid providerId, IReadOnlyList<WorkingHour> rows, CancellationToken ct = default);
}

/// <summary>
/// Application service for reading and atomically replacing provider split-shift working hours (FR-021).
/// </summary>
public interface IWorkingHoursService
{
    Task<WorkingHoursResponse> GetAsync(Guid providerId, CancellationToken ct = default);
    Task<WorkingHoursResponse> ReplaceAsync(Guid providerId, UpdateWorkingHoursRequest request, CancellationToken ct = default);
}

/// <summary>
/// Persistence port for provider-specific and clinic-wide blocked time slots.
/// </summary>
public interface IBlockedSlotStore
{
    Task<IReadOnlyList<BlockedSlotResponse>> ListAsync(DateTime fromUtc, DateTime toUtc, Guid? providerId, CancellationToken ct = default);
    Task<BlockedSlotResponse> CreateAsync(Guid? providerId, DateTime startUtc, DateTime endUtc, string? reason, CancellationToken ct = default);
    Task<bool> DeleteAsync(Guid id, CancellationToken ct = default);
}

/// <summary>
/// Application service for listing, creating, and deleting blocked time slots (FR-022).
/// </summary>
public interface IBlockedSlotService
{
    Task<IReadOnlyList<BlockedSlotResponse>> ListAsync(DateTime fromUtc, DateTime toUtc, Guid? providerId, CancellationToken ct = default);
    Task<BlockedSlotResponse> CreateAsync(CreateBlockedSlotRequest request, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}
