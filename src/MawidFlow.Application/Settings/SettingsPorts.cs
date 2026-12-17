namespace MawidFlow.Application.Settings;

/// <summary>
/// Persistence port for the singleton <c>BusinessSettings</c> row.
/// </summary>
public interface IBusinessSettingsStore
{
    Task<BusinessSettingsSnapshot> GetAsync(CancellationToken ct = default);
    Task<BusinessSettingsSnapshot> UpdateAsync(UpdateBusinessSettingsRequest request, CancellationToken ct = default);
}

/// <summary>
/// In-memory cache port for <see cref="BusinessSettingsSnapshot"/> (FR-062).
/// </summary>
public interface IBusinessSettingsCache
{
    bool TryGet(out BusinessSettingsSnapshot settings);
    void Set(BusinessSettingsSnapshot settings);
    void Evict();
}

/// <summary>
/// Application service for reading and updating business settings.
/// </summary>
public interface IBusinessSettingsService
{
    Task<BusinessSettingsSnapshot> GetCurrentAsync(CancellationToken ct = default);
    Task<PublicSettingsResponse> GetPublicAsync(CancellationToken ct = default);
    Task<AdminSettingsResponse> GetAdminAsync(CancellationToken ct = default);
    Task<AdminSettingsResponse> UpdateAsync(UpdateBusinessSettingsRequest request, CancellationToken ct = default);
}
