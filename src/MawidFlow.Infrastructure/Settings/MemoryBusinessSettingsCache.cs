using MawidFlow.Application.Settings;
using Microsoft.Extensions.Caching.Memory;

namespace MawidFlow.Infrastructure.Settings;

/// <summary>
/// <see cref="IMemoryCache"/>-backed cache for <see cref="BusinessSettingsSnapshot"/> (FR-062).
/// </summary>
public sealed class MemoryBusinessSettingsCache(IMemoryCache memoryCache) : IBusinessSettingsCache
{
    public const string CacheKey = "mawidflow:business-settings";

    private static readonly TimeSpan SlidingExpiration = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan AbsoluteExpiration = TimeSpan.FromMinutes(60);

    public bool TryGet(out BusinessSettingsSnapshot settings)
    {
        if (memoryCache.TryGetValue(CacheKey, out BusinessSettingsSnapshot? cached) && cached is not null)
        {
            settings = cached;
            return true;
        }

        settings = null!;
        return false;
    }

    public void Set(BusinessSettingsSnapshot settings)
    {
        memoryCache.Set(
            CacheKey,
            settings,
            new MemoryCacheEntryOptions
            {
                SlidingExpiration = SlidingExpiration,
                AbsoluteExpirationRelativeToNow = AbsoluteExpiration
            });
    }

    public void Evict() => memoryCache.Remove(CacheKey);
}
