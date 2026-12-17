using MawidFlow.Domain.Common;

namespace MawidFlow.Application.Catalog;

/// <summary>
/// Coordinates public filtered reads and administrative catalog management for providers (FR-002, FR-020).
/// </summary>
public sealed class ProviderCatalogService(IProviderStore store) : IProviderCatalogService
{
    public async Task<IReadOnlyList<PublicProviderResponse>> GetPublicByServiceAsync(
        Guid serviceId,
        CancellationToken ct = default) =>
        await store.GetPublicByServiceAsync(serviceId, ct)
            ?? throw new DomainException(DomainErrors.NotFound());

    public Task<IReadOnlyList<AdminProviderResponse>> GetAdminProvidersAsync(CancellationToken ct = default) =>
        store.GetAllAdminAsync(ct);

    public Task<AdminProviderResponse> CreateAsync(CreateProviderRequest request, CancellationToken ct = default) =>
        store.CreateAsync(request, ct);

    public async Task<AdminProviderResponse> UpdateAsync(
        Guid id,
        UpdateProviderRequest request,
        CancellationToken ct = default) =>
        await store.UpdateAsync(id, request, ct)
            ?? throw new DomainException(DomainErrors.NotFound());

    public async Task<AdminProviderResponse> ReplaceServicesAsync(
        Guid providerId,
        ReplaceProviderServicesRequest request,
        CancellationToken ct = default) =>
        await store.ReplaceServicesAsync(providerId, request.ServiceIds, ct)
            ?? throw new DomainException(DomainErrors.NotFound());
}
