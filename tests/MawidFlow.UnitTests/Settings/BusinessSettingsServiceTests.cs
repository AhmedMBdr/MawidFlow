using MawidFlow.Application.Settings;
using MawidFlow.Domain.Common;
using MawidFlow.Domain.Enums;
using Xunit;

namespace MawidFlow.UnitTests.Settings;

[Trait("Category", "CatalogAndSettings")]
public sealed class BusinessSettingsServiceTests
{
    private static readonly BusinessSettingsSnapshot InitialSnapshot = new(
        NameAr: "عيادة موعد فلو",
        NameEn: "MawidFlow Clinic",
        LogoUrl: null,
        PrimaryColor: "#0F766E",
        TimeZoneId: "Africa/Cairo",
        DefaultLocale: "ar",
        Currency: "EGP",
        WhatsAppNumber: "+201000000000",
        CancellationCutoffHours: 12,
        TerminologyPreset: TerminologyPreset.DoctorPatient,
        RowVersion: 1u,
        UpdatedAtUtc: new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));

    private static UpdateBusinessSettingsRequest CreateUpdateRequest() =>
        new(
            NameAr: "عيادة النور",
            NameEn: "Al-Nour Clinic",
            LogoUrl: "https://cdn.example.com/logo.png",
            PrimaryColor: "#1D4ED8",
            TimeZoneId: "Africa/Cairo",
            DefaultLocale: "en",
            Currency: "EGP",
            WhatsAppNumber: "+201001234567",
            CancellationCutoffHours: 24,
            TerminologyPreset: TerminologyPreset.SpecialistClient,
            RowVersion: 1u);

    [Fact]
    public async Task GetPublicAsync_ReturnsCachedSnapshot_WithoutCallingStore()
    {
        var store = new FakeBusinessSettingsStore(InitialSnapshot);
        var cache = new FakeBusinessSettingsCache();
        cache.Set(InitialSnapshot);
        var service = new BusinessSettingsService(store, cache);

        var response = await service.GetPublicAsync(CancellationToken.None);

        Assert.Equal("MawidFlow Clinic", response.NameEn);
        Assert.Equal("#0F766E", response.PrimaryColor);
        Assert.Equal(0, store.GetCalls);
    }

    [Fact]
    public async Task GetPublicAsync_OnCacheMiss_LoadsFromStoreAndPopulatesCache()
    {
        var store = new FakeBusinessSettingsStore(InitialSnapshot);
        var cache = new FakeBusinessSettingsCache();
        var service = new BusinessSettingsService(store, cache);

        var first = await service.GetPublicAsync(CancellationToken.None);
        var second = await service.GetPublicAsync(CancellationToken.None);

        Assert.Equal("MawidFlow Clinic", first.NameEn);
        Assert.Equal("MawidFlow Clinic", second.NameEn);
        Assert.Equal(1, store.GetCalls);
        Assert.Equal(1, cache.SetCalls);
    }

    [Fact]
    public async Task UpdateAsync_OnSuccess_CallsStoreAndEvictsCache()
    {
        var updatedSnapshot = InitialSnapshot with
        {
            NameEn = "Al-Nour Clinic",
            PrimaryColor = "#1D4ED8",
            RowVersion = 2u
        };
        var store = new FakeBusinessSettingsStore(InitialSnapshot, updateResult: updatedSnapshot);
        var cache = new FakeBusinessSettingsCache();
        cache.Set(InitialSnapshot);
        var service = new BusinessSettingsService(store, cache);

        var response = await service.UpdateAsync(CreateUpdateRequest(), CancellationToken.None);

        Assert.Equal("Al-Nour Clinic", response.NameEn);
        Assert.Equal("#1D4ED8", response.PrimaryColor);
        Assert.Equal(2u, response.RowVersion);
        Assert.Equal(1, store.UpdateCalls);
        Assert.Equal(1, cache.EvictCalls);
        Assert.False(cache.TryGet(out _));
    }

    [Fact]
    public async Task UpdateAsync_WhenStoreThrowsConcurrencyConflict_DoesNotEvictCache()
    {
        var store = new FakeBusinessSettingsStore(
            InitialSnapshot,
            updateException: new ConcurrencyConflictException());
        var cache = new FakeBusinessSettingsCache();
        cache.Set(InitialSnapshot);
        var service = new BusinessSettingsService(store, cache);

        await Assert.ThrowsAsync<ConcurrencyConflictException>(() =>
            service.UpdateAsync(CreateUpdateRequest(), CancellationToken.None));

        Assert.Equal(1, store.UpdateCalls);
        Assert.Equal(0, cache.EvictCalls);
        Assert.True(cache.TryGet(out var stillCached));
        Assert.Equal(InitialSnapshot, stillCached);
    }

    private sealed class FakeBusinessSettingsStore(
        BusinessSettingsSnapshot current,
        BusinessSettingsSnapshot? updateResult = null,
        Exception? updateException = null) : IBusinessSettingsStore
    {
        public int GetCalls { get; private set; }
        public int UpdateCalls { get; private set; }

        public Task<BusinessSettingsSnapshot> GetAsync(CancellationToken ct = default)
        {
            GetCalls++;
            return Task.FromResult(current);
        }

        public Task<BusinessSettingsSnapshot> UpdateAsync(
            UpdateBusinessSettingsRequest request,
            CancellationToken ct = default)
        {
            UpdateCalls++;
            if (updateException is not null)
            {
                throw updateException;
            }

            return Task.FromResult(updateResult ?? current);
        }
    }

    private sealed class FakeBusinessSettingsCache : IBusinessSettingsCache
    {
        private BusinessSettingsSnapshot? _cached;

        public int SetCalls { get; private set; }
        public int EvictCalls { get; private set; }

        public bool TryGet(out BusinessSettingsSnapshot settings)
        {
            if (_cached is not null)
            {
                settings = _cached;
                return true;
            }

            settings = null!;
            return false;
        }

        public void Set(BusinessSettingsSnapshot settings)
        {
            SetCalls++;
            _cached = settings;
        }

        public void Evict()
        {
            EvictCalls++;
            _cached = null;
        }
    }
}
