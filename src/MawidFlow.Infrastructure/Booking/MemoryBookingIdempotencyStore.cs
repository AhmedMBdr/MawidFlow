using MawidFlow.Application.Booking;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Primitives;

namespace MawidFlow.Infrastructure.Booking;

/// <summary>
/// <see cref="IMemoryCache"/>-backed idempotency store with a 10-minute TTL and atomic <see cref="CancellationChangeToken"/> reset.
/// </summary>
public sealed class MemoryBookingIdempotencyStore(
    IMemoryCache memoryCache,
    TimeProvider timeProvider) : IBookingIdempotencyStore, IDisposable
{
    private const string KeyPrefix = "mwf:idempotency:";
    private static readonly TimeSpan EntryTtl = TimeSpan.FromMinutes(10);

    private readonly object _lock = new();
    private CancellationTokenSource _resetCts = new();

    public bool TryGet(string key, out CreatePublicBookingResponse? response)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            response = null;
            return false;
        }

        if (memoryCache.TryGetValue(KeyPrefix + key, out CacheEntry? entry)
            && entry is not null
            && timeProvider.GetUtcNow().UtcDateTime < entry.ExpiresAtUtc)
        {
            response = entry.Response;
            return true;
        }

        response = null;
        return false;
    }

    public void Set(string key, CreatePublicBookingResponse response)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return;
        }

        var expiresAtUtc = timeProvider.GetUtcNow().UtcDateTime.Add(EntryTtl);
        lock (_lock)
        {
            var options = new MemoryCacheEntryOptions
            {
                AbsoluteExpirationRelativeToNow = EntryTtl
            };
            options.ExpirationTokens.Add(new CancellationChangeToken(_resetCts.Token));
            memoryCache.Set(KeyPrefix + key, new CacheEntry(response, expiresAtUtc), options);
        }
    }

    public void Clear()
    {
        lock (_lock)
        {
            var previous = _resetCts;
            _resetCts = new CancellationTokenSource();
            previous.Cancel();
            previous.Dispose();
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _resetCts.Dispose();
        }
    }

    private sealed record CacheEntry(CreatePublicBookingResponse Response, DateTime ExpiresAtUtc);
}
