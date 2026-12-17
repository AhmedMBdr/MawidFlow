using MawidFlow.Application.Booking;
using MawidFlow.Application.Common.Options;
using MawidFlow.Application.Scheduling;
using MawidFlow.Domain.Common;
using MawidFlow.Domain.Entities;
using MawidFlow.Domain.Enums;
using Xunit;

namespace MawidFlow.UnitTests.Booking;

public sealed class AlternativeSlotFinderTests
{
    private static readonly TimeZoneInfo CairoTz = TimeZoneInfo.FindSystemTimeZoneById("Africa/Cairo");
    private static readonly DateOnly TargetDate = new(2026, 6, 1); // Monday (+03:00 in Cairo)
    private static readonly DateTime NowUtc = new(2026, 5, 30, 8, 0, 0, DateTimeKind.Utc);

    private static readonly Guid ServiceId = Guid.Parse("01947000-0000-7000-8000-000000000001");
    private static readonly Guid RequestedProviderId = Guid.Parse("01947000-0000-7000-8000-000000000011");
    private static readonly Guid OtherProvider1Id = Guid.Parse("01947000-0000-7000-8000-000000000012");
    private static readonly Guid OtherProvider2Id = Guid.Parse("01947000-0000-7000-8000-000000000013");
    private static readonly Guid OtherProvider3Id = Guid.Parse("01947000-0000-7000-8000-000000000014");

    private static AlternativeSlotFinder CreateSut(
        IAlternativeSlotDataStore store,
        MawidFlowOptions? options = null)
    {
        var opts = options ?? new MawidFlowOptions();
        var engine = new SlotCalculationEngine(new FakeTimeProvider(new DateTimeOffset(NowUtc)), opts);
        return new AlternativeSlotFinder(store, engine, opts);
    }

    private static WorkingHour Shift(Guid providerId, TimeOnly start, TimeOnly end) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            ProviderId = providerId,
            DayOfWeek = (short)TargetDate.DayOfWeek,
            StartTime = start,
            EndTime = end
        };

    [Fact]
    public async Task FindAlternativesAsync_RanksSameProviderByDistanceAndEarlierTieBreakThenOtherProviders_CappedAt5()
    {
        // Requested slot: 10:15 local (Cairo +03:00 -> 07:15 UTC), duration 15m, buffer 0m.
        // Requested provider working 10:00..11:15:
        //   10:00 (-15m), 10:15 (requested - blocked by existing appt), 10:30 (+15m), 10:45 (blocked), 11:00 (+45m)
        // Other providers 1, 2, 3 all work 10:00..11:00 (ordered by DisplayOrder/NameEn),
        // so all 3 are free at exact 10:15; AlternativeSlotsMax = 5 caps after OtherProvider2.
        var requestedStartUtc = BusinessTimeConverter.ConvertLocalToUtc(TargetDate, new TimeOnly(10, 15), CairoTz);
        var minus15 = requestedStartUtc.AddMinutes(-15);
        var plus15 = requestedStartUtc.AddMinutes(15);
        var plus45 = requestedStartUtc.AddMinutes(45);

        var requestedAppt1 = new ExistingAppointmentSlot(
            Guid.CreateVersion7(),
            requestedStartUtc,
            requestedStartUtc.AddMinutes(15),
            AppointmentStatus.Confirmed);
        var requestedAppt2 = new ExistingAppointmentSlot(
            Guid.CreateVersion7(),
            requestedStartUtc.AddMinutes(30),
            requestedStartUtc.AddMinutes(45),
            AppointmentStatus.Confirmed);

        var scheduleData = new AlternativeSlotScheduleData(
            ServiceDurationMinutes: 15,
            ServiceBufferMinutes: 0,
            Providers:
            [
                new AlternativeProviderSchedule(
                    RequestedProviderId,
                    "د. سارة",
                    "Dr. Sara",
                    [Shift(RequestedProviderId, new TimeOnly(10, 0), new TimeOnly(11, 15))],
                    [requestedAppt1, requestedAppt2]),
                new AlternativeProviderSchedule(
                    OtherProvider1Id,
                    "د. عمر",
                    "Dr. Omar",
                    [Shift(OtherProvider1Id, new TimeOnly(10, 0), new TimeOnly(11, 0))],
                    []),
                new AlternativeProviderSchedule(
                    OtherProvider2Id,
                    "د. ليلى",
                    "Dr. Laila",
                    [Shift(OtherProvider2Id, new TimeOnly(10, 0), new TimeOnly(11, 0))],
                    []),
                new AlternativeProviderSchedule(
                    OtherProvider3Id,
                    "د. طارق",
                    "Dr. Tarek",
                    [Shift(OtherProvider3Id, new TimeOnly(10, 0), new TimeOnly(11, 0))],
                    [])
            ],
            BlockedSlots: []);

        var store = new FakeAlternativeSlotDataStore(scheduleData);
        var sut = CreateSut(store);

        var alternatives = await sut.FindAlternativesAsync(
            ServiceId,
            RequestedProviderId,
            requestedStartUtc,
            CairoTz,
            SlotQueryMode.Public,
            ct: CancellationToken.None);

        Assert.Equal(5, alternatives.Count);
        Assert.False(store.LastAllowInactiveService);
        Assert.Equal(
            [
                new SlotAlternative(RequestedProviderId, "د. سارة", "Dr. Sara", minus15, minus15.AddMinutes(15)),
                new SlotAlternative(RequestedProviderId, "د. سارة", "Dr. Sara", plus15, plus15.AddMinutes(15)),
                new SlotAlternative(RequestedProviderId, "د. سارة", "Dr. Sara", plus45, plus45.AddMinutes(15)),
                new SlotAlternative(OtherProvider1Id, "د. عمر", "Dr. Omar", requestedStartUtc, requestedStartUtc.AddMinutes(15)),
                new SlotAlternative(OtherProvider2Id, "د. ليلى", "Dr. Laila", requestedStartUtc, requestedStartUtc.AddMinutes(15))
            ],
            alternatives);
    }

    [Fact]
    public async Task FindAlternativesAsync_WhenNoOpenSlotsOrNoData_ReturnsEmptyList()
    {
        var requestedStartUtc = BusinessTimeConverter.ConvertLocalToUtc(TargetDate, new TimeOnly(10, 0), CairoTz);

        var storeNull = new FakeAlternativeSlotDataStore(null);
        var sutNull = CreateSut(storeNull);
        var emptyFromNull = await sutNull.FindAlternativesAsync(
            ServiceId,
            RequestedProviderId,
            requestedStartUtc,
            CairoTz,
            SlotQueryMode.Public,
            allowInactiveService: true);

        Assert.Empty(emptyFromNull);
        Assert.True(storeNull.LastAllowInactiveService);

        var allBlockedData = new AlternativeSlotScheduleData(
            ServiceDurationMinutes: 30,
            ServiceBufferMinutes: 0,
            Providers:
            [
                new AlternativeProviderSchedule(
                    RequestedProviderId,
                    "د. سارة",
                    "Dr. Sara",
                    [Shift(RequestedProviderId, new TimeOnly(10, 0), new TimeOnly(11, 0))],
                    []),
                new AlternativeProviderSchedule(
                    OtherProvider1Id,
                    "د. عمر",
                    "Dr. Omar",
                    [Shift(OtherProvider1Id, new TimeOnly(10, 0), new TimeOnly(11, 0))],
                    [
                        new ExistingAppointmentSlot(
                            Guid.CreateVersion7(),
                            requestedStartUtc,
                            requestedStartUtc.AddMinutes(30),
                            AppointmentStatus.Pending)
                    ])
            ],
            BlockedSlots:
            [
                new BlockedTimeSlot
                {
                    Id = Guid.CreateVersion7(),
                    ProviderId = RequestedProviderId,
                    StartUtc = requestedStartUtc.AddHours(-1),
                    EndUtc = requestedStartUtc.AddHours(2)
                }
            ]);

        var sutBlocked = CreateSut(new FakeAlternativeSlotDataStore(allBlockedData));
        var emptyFromBlocks = await sutBlocked.FindAlternativesAsync(
            ServiceId,
            RequestedProviderId,
            requestedStartUtc,
            CairoTz,
            SlotQueryMode.Public);

        Assert.Empty(emptyFromBlocks);
    }

    private sealed class FakeAlternativeSlotDataStore(AlternativeSlotScheduleData? data) : IAlternativeSlotDataStore
    {
        public bool? LastAllowInactiveService { get; private set; }

        public Task<AlternativeSlotScheduleData?> LoadForAlternativesAsync(
            Guid serviceId,
            Guid requestedProviderId,
            short dayOfWeek,
            DateTime windowStartUtc,
            DateTime windowEndUtc,
            bool allowInactiveService = false,
            CancellationToken ct = default)
        {
            LastAllowInactiveService = allowInactiveService;
            return Task.FromResult(data);
        }
    }

    private sealed class FakeTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
