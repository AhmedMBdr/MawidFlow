namespace MawidFlow.Application.Settings;

/// <summary>
/// Coordinates cached reads and optimistic-concurrency updates of business settings (FR-061, FR-062, FR-028).
/// </summary>
public sealed class BusinessSettingsService(
    IBusinessSettingsStore store,
    IBusinessSettingsCache cache) : IBusinessSettingsService
{
    public async Task<BusinessSettingsSnapshot> GetCurrentAsync(CancellationToken ct = default)
    {
        if (cache.TryGet(out var cached))
        {
            return cached;
        }

        var snapshot = await store.GetAsync(ct);
        cache.Set(snapshot);
        return snapshot;
    }

    public async Task<PublicSettingsResponse> GetPublicAsync(CancellationToken ct = default)
    {
        var current = await GetCurrentAsync(ct);
        return new PublicSettingsResponse(
            current.NameAr,
            current.NameEn,
            current.LogoUrl,
            current.PrimaryColor,
            current.TimeZoneId,
            current.DefaultLocale,
            current.Currency,
            current.WhatsAppNumber,
            current.CancellationCutoffHours,
            current.TerminologyPreset);
    }

    public async Task<AdminSettingsResponse> GetAdminAsync(CancellationToken ct = default)
    {
        var current = await store.GetAsync(ct);
        return ToAdminResponse(current);
    }

    public async Task<AdminSettingsResponse> UpdateAsync(
        UpdateBusinessSettingsRequest request,
        CancellationToken ct = default)
    {
        var updated = await store.UpdateAsync(request, ct);
        cache.Evict();
        return ToAdminResponse(updated);
    }

    private static AdminSettingsResponse ToAdminResponse(BusinessSettingsSnapshot snapshot) =>
        new(
            snapshot.NameAr,
            snapshot.NameEn,
            snapshot.LogoUrl,
            snapshot.PrimaryColor,
            snapshot.TimeZoneId,
            snapshot.DefaultLocale,
            snapshot.Currency,
            snapshot.WhatsAppNumber,
            snapshot.CancellationCutoffHours,
            snapshot.TerminologyPreset,
            snapshot.RowVersion,
            snapshot.UpdatedAtUtc);
}
