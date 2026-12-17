using MawidFlow.Application.Booking;
using MawidFlow.Application.Common.Options;
using MawidFlow.Domain.Enums;
using MawidFlow.Infrastructure.Booking;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using Xunit;

namespace MawidFlow.UnitTests.Booking;

public sealed class BookingCacheStoresTests
{
    private static readonly DateTimeOffset InitialUtc = new(2026, 6, 1, 10, 0, 0, TimeSpan.Zero);

    private static CreatePublicBookingResponse SampleResponse(string referenceCode = "MWF-2026-0001") =>
        new(
            ReferenceCode: referenceCode,
            Status: AppointmentStatus.Pending,
            StartUtc: new DateTime(2026, 6, 2, 9, 0, 0, DateTimeKind.Utc),
            EndUtc: new DateTime(2026, 6, 2, 9, 30, 0, DateTimeKind.Utc),
            ServiceNameAr: "استشارة",
            ServiceNameEn: "Consultation",
            ProviderNameAr: "د. أحمد",
            ProviderNameEn: "Dr. Ahmed",
            Price: 300m,
            Currency: "EGP",
            TimeZoneId: "Africa/Cairo",
            WhatsAppUrl: "https://wa.me/201000000000");

    [Fact]
    public void IdempotencyStore_ReturnsCachedResponseWithinTenMinutes_AndMissesAfterExpiry()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var clock = new FakeTimeProvider(InitialUtc);
        using var store = new MemoryBookingIdempotencyStore(cache, clock);
        var expected = SampleResponse();

        store.Set("idem-key-1", expected);

        clock.Advance(TimeSpan.FromMinutes(9) + TimeSpan.FromSeconds(59));
        Assert.True(store.TryGet("idem-key-1", out var hit));
        Assert.Equal(expected, hit);

        clock.Advance(TimeSpan.FromSeconds(2));
        Assert.False(store.TryGet("idem-key-1", out var miss));
        Assert.Null(miss);
    }

    [Fact]
    public void IdempotencyStore_ClearEvictsAllEntriesWithoutRemovingUnrelatedCacheKeys()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var clock = new FakeTimeProvider(InitialUtc);
        using var store = new MemoryBookingIdempotencyStore(cache, clock);

        cache.Set("unrelated:key", "keep-me");
        store.Set("idem-key-1", SampleResponse("MWF-2026-0001"));
        store.Set("idem-key-2", SampleResponse("MWF-2026-0002"));

        store.Clear();

        Assert.False(store.TryGet("idem-key-1", out _));
        Assert.False(store.TryGet("idem-key-2", out _));
        Assert.Equal("keep-me", cache.Get<string>("unrelated:key"));

        // New entries after Clear() must still be cached normally.
        var fresh = SampleResponse("MWF-2026-0003");
        store.Set("idem-key-3", fresh);
        Assert.True(store.TryGet("idem-key-3", out var afterClear));
        Assert.Equal(fresh, afterClear);
    }

    [Fact]
    public void LockoutStore_FourFailuresDoNotLockOut_FifthActivatesThirtyMinuteLockout()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var clock = new FakeTimeProvider(InitialUtc);
        using var store = new MemoryManageLookupLockoutStore(
            cache,
            clock,
            Options.Create(new MawidFlowOptions()));

        const string code = "MWF-2026-0042";

        for (var i = 0; i < 4; i++)
        {
            store.RecordFailure(code);
            Assert.False(store.TryGetLockoutRemaining(code, out _));
        }

        store.RecordFailure(code);

        Assert.True(store.TryGetLockoutRemaining(code, out var remaining));
        Assert.Equal(TimeSpan.FromMinutes(30), remaining);

        clock.Advance(TimeSpan.FromMinutes(30) + TimeSpan.FromSeconds(1));
        Assert.False(store.TryGetLockoutRemaining(code, out var expiredRemaining));
        Assert.Equal(TimeSpan.Zero, expiredRemaining);
    }

    [Fact]
    public void LockoutStore_ResetClearsCodeAndClearEvictsOnlyLockoutKeys()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var clock = new FakeTimeProvider(InitialUtc);
        using var store = new MemoryManageLookupLockoutStore(
            cache,
            clock,
            Options.Create(new MawidFlowOptions()));

        cache.Set("unrelated:settings", "still-here");

        const string codeA = "MWF-2026-0100";
        const string codeB = "MWF-2026-0101";

        for (var i = 0; i < 5; i++)
        {
            store.RecordFailure(codeA);
            store.RecordFailure(codeB);
        }

        Assert.True(store.TryGetLockoutRemaining(codeA, out _));
        Assert.True(store.TryGetLockoutRemaining(codeB, out _));

        store.Reset(codeA);
        Assert.False(store.TryGetLockoutRemaining(codeA, out _));
        Assert.True(store.TryGetLockoutRemaining(codeB, out _));

        store.Clear();
        Assert.False(store.TryGetLockoutRemaining(codeB, out _));
        Assert.Equal("still-here", cache.Get<string>("unrelated:settings"));
    }

    [Fact]
    public void LockoutStore_FailureWindowResetsAfterThirtyMinutesOfInactivity()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var clock = new FakeTimeProvider(InitialUtc);
        using var store = new MemoryManageLookupLockoutStore(
            cache,
            clock,
            Options.Create(new MawidFlowOptions()));

        const string code = "MWF-2026-0200";

        for (var i = 0; i < 4; i++)
        {
            store.RecordFailure(code);
        }

        clock.Advance(TimeSpan.FromMinutes(30) + TimeSpan.FromSeconds(1));

        // Previous 4 failures aged out, so this counts as failure #1.
        store.RecordFailure(code);
        Assert.False(store.TryGetLockoutRemaining(code, out _));

        // Needs 4 more failures (5 total in the new window) to trigger lockout.
        for (var i = 0; i < 3; i++)
        {
            store.RecordFailure(code);
            Assert.False(store.TryGetLockoutRemaining(code, out _));
        }

        store.RecordFailure(code);
        Assert.True(store.TryGetLockoutRemaining(code, out var remaining));
        Assert.Equal(TimeSpan.FromMinutes(30), remaining);
    }

    private sealed class FakeTimeProvider(DateTimeOffset initialUtcNow) : TimeProvider
    {
        private DateTimeOffset _utcNow = initialUtcNow;

        public void Advance(TimeSpan duration) => _utcNow = _utcNow.Add(duration);

        public override DateTimeOffset GetUtcNow() => _utcNow;
    }
}
