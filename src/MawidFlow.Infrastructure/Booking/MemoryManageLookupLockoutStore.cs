using MawidFlow.Application.Booking;
using MawidFlow.Application.Common.Options;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;

namespace MawidFlow.Infrastructure.Booking;

/// <summary>
/// <see cref="IMemoryCache"/>-backed per-code lockout store (5 failures / 30 minutes) with atomic <see cref="CancellationChangeToken"/> reset.
/// </summary>
public sealed class MemoryManageLookupLockoutStore(
    IMemoryCache memoryCache,
    TimeProvider timeProvider,
    IOptions<MawidFlowOptions> options) : IManageLookupLockoutStore, IDisposable
{
    private const string KeyPrefix = "mwf:lookup-lockout:";

    private readonly object _lock = new();
    private CancellationTokenSource _resetCts = new();

    private int MaxFailures => Math.Max(1, options.Value.ManageLookup.MaxFailures);
    private TimeSpan LockoutDuration => TimeSpan.FromMinutes(Math.Max(1, options.Value.ManageLookup.LockoutMinutes));

    public bool TryGetLockoutRemaining(string normalizedReferenceCode, out TimeSpan remaining)
    {
        if (string.IsNullOrWhiteSpace(normalizedReferenceCode))
        {
            remaining = TimeSpan.Zero;
            return false;
        }

        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        lock (_lock)
        {
            var cacheKey = KeyPrefix + normalizedReferenceCode;
            if (memoryCache.TryGetValue(cacheKey, out LockoutEntry? entry)
                && entry is not null
                && entry.LockedUntilUtc is DateTime lockedUntilUtc)
            {
                if (nowUtc < lockedUntilUtc)
                {
                    remaining = lockedUntilUtc - nowUtc;
                    return true;
                }

                memoryCache.Remove(cacheKey);
            }

            remaining = TimeSpan.Zero;
            return false;
        }
    }

    public void RecordFailure(string normalizedReferenceCode)
    {
        if (string.IsNullOrWhiteSpace(normalizedReferenceCode))
        {
            return;
        }

        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        var window = LockoutDuration;
        var maxFailures = MaxFailures;

        lock (_lock)
        {
            var cacheKey = KeyPrefix + normalizedReferenceCode;
            memoryCache.TryGetValue(cacheKey, out LockoutEntry? existing);

            int failures;
            DateTime? lockedUntilUtc = null;

            if (existing is null
                || (existing.LockedUntilUtc is DateTime previousLock && nowUtc >= previousLock)
                || (existing.LockedUntilUtc is null && nowUtc - existing.LastFailureUtc >= window))
            {
                failures = 1;
            }
            else if (existing.LockedUntilUtc is DateTime activeLock)
            {
                failures = existing.FailureCount;
                lockedUntilUtc = activeLock;
            }
            else
            {
                failures = existing.FailureCount + 1;
            }

            if (lockedUntilUtc is null && failures >= maxFailures)
            {
                lockedUntilUtc = nowUtc.Add(window);
            }

            var updated = new LockoutEntry(failures, nowUtc, lockedUntilUtc);
            var entryOptions = new MemoryCacheEntryOptions
            {
                AbsoluteExpirationRelativeToNow = window
            };
            entryOptions.ExpirationTokens.Add(new CancellationChangeToken(_resetCts.Token));
            memoryCache.Set(cacheKey, updated, entryOptions);
        }
    }

    public void Reset(string normalizedReferenceCode)
    {
        if (string.IsNullOrWhiteSpace(normalizedReferenceCode))
        {
            return;
        }

        lock (_lock)
        {
            memoryCache.Remove(KeyPrefix + normalizedReferenceCode);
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

    private sealed record LockoutEntry(int FailureCount, DateTime LastFailureUtc, DateTime? LockedUntilUtc);
}
