using MawidFlow.Domain.Common;

namespace MawidFlow.Application.Catalog;

/// <summary>
/// Coordinates public filtered reads and administrative catalog management for services (FR-001, FR-019).
/// </summary>
public sealed class ServiceCatalogService(IServiceStore store) : IServiceCatalogService
{
    public Task<IReadOnlyList<PublicServiceResponse>> GetPublicServicesAsync(CancellationToken ct = default) =>
        store.GetPublicAsync(ct);

    public Task<IReadOnlyList<AdminServiceResponse>> GetAdminServicesAsync(CancellationToken ct = default) =>
        store.GetAllAsync(ct);

    public Task<AdminServiceResponse> CreateAsync(CreateServiceRequest request, CancellationToken ct = default) =>
        store.CreateAsync(request, ct);

    public async Task<AdminServiceResponse> UpdateAsync(
        Guid id,
        UpdateServiceRequest request,
        CancellationToken ct = default) =>
        await store.UpdateAsync(id, request, ct)
            ?? throw new DomainException(DomainErrors.NotFound());
}
