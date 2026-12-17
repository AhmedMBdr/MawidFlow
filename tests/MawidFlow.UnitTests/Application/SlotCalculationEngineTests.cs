using MawidFlow.Application.Common.Options;
using MawidFlow.Application.Scheduling;
using MawidFlow.Domain.Common;
using MawidFlow.Domain.Entities;
using MawidFlow.Domain.Enums;
using Xunit;

namespace MawidFlow.UnitTests.Application;

public sealed class SlotCalculationEngineTests
{
    private static readonly TimeZoneInfo CairoTz = TimeZoneInfo.FindSystemTimeZoneById("Africa/Cairo");
    private static readonly TimeZoneInfo RiyadhTz = TimeZoneInfo.FindSystemTimeZoneById("Asia/Riyadh");
    private static readonly Guid ProviderA = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid ProviderB = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private sealed class FakeTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private static SlotCalculationEngine CreateEngine(DateTime utcNow, MawidFlowOptions? options = null) =>
        new(new FakeTimeProvider(new DateTimeOffset(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc))), options ?? new MawidFlowOptions());

    private static WorkingHour Shift(Guid providerId, DayOfWeek day, int startHour, int startMinute, int endHour, int endMinute) =>
        new()
        {
            Id = Guid.NewGuid(),
            ProviderId = providerId,
            DayOfWeek = (short)day,
            StartTime = new TimeOnly(startHour, startMinute),
            EndTime = new TimeOnly(endHour, endMinute)
        };

    [Fact]
    public void CalculateSlots_SingleShift_Produces15AlignedSlots_AndIgnoresOtherDays()
    {
        // 2026-06-01 is Monday (+03:00 in Cairo)
        var date = new DateOnly(2026, 6, 1);
        var engine = CreateEngine(new DateTime(2026, 5, 30, 8, 0, 0, DateTimeKind.Utc));
        var workingHours = new[]
        {
            Shift(ProviderA, DayOfWeek.Sunday, 9, 0, 12, 0),
            Shift(ProviderA, DayOfWeek.Monday, 10, 0, 14, 0)
        };

        var slots = engine.CalculateSlots(new SlotCalculationRequest(
            ProviderA, date, 30, 0, CairoTz, SlotQueryMode.Public, workingHours, [], []));

        Assert.Equal(15, slots.Count);
        Assert.Equal(BusinessTimeConverter.ConvertLocalToUtc(date, new TimeOnly(10, 0), CairoTz), slots[0].StartUtc);
        Assert.Equal(BusinessTimeConverter.ConvertLocalToUtc(date, new TimeOnly(10, 30), CairoTz), slots[0].EndUtc);
        Assert.Equal(BusinessTimeConverter.ConvertLocalToUtc(date, new TimeOnly(13, 30), CairoTz), slots[^1].StartUtc);
        Assert.Equal(BusinessTimeConverter.ConvertLocalToUtc(date, new TimeOnly(14, 0), CairoTz), slots[^1].EndUtc);
    }

    [Fact]
    public void CalculateSlots_DayWithNoMatchingWorkingHours_ReturnsEmpty()
    {
        var date = new DateOnly(2026, 6, 1); // Monday
        var engine = CreateEngine(new DateTime(2026, 5, 30, 8, 0, 0, DateTimeKind.Utc));
        var workingHours = new[] { Shift(ProviderA, DayOfWeek.Tuesday, 10, 0, 14, 0) };

        var slots = engine.CalculateSlots(new SlotCalculationRequest(
            ProviderA, date, 30, 0, CairoTz, SlotQueryMode.Public, workingHours, [], []));

        Assert.Empty(slots);
    }

    [Fact]
    public void CalculateSlots_SplitShifts_ProducesAlignedSlotsInBothWindowsWithGapBetween()
    {
        var date = new DateOnly(2026, 6, 1);
        var engine = CreateEngine(new DateTime(2026, 5, 30, 8, 0, 0, DateTimeKind.Utc));
        var workingHours = new[]
        {
            Shift(ProviderA, DayOfWeek.Monday, 17, 0, 21, 0),
            Shift(ProviderA, DayOfWeek.Monday, 10, 0, 14, 0)
        };

        var slots = engine.CalculateSlots(new SlotCalculationRequest(
            ProviderA, date, 60, 0, CairoTz, SlotQueryMode.Public, workingHours, [], []));

        var gapStart = BusinessTimeConverter.ConvertLocalToUtc(date, new TimeOnly(13, 15), CairoTz);
        var gapEnd = BusinessTimeConverter.ConvertLocalToUtc(date, new TimeOnly(16, 45), CairoTz);

        Assert.DoesNotContain(slots, s => s.StartUtc >= gapStart && s.StartUtc <= gapEnd);
        Assert.Equal(26, slots.Count); // 13 in morning (10:00..13:00) + 13 in evening (17:00..20:00)
        Assert.Equal(BusinessTimeConverter.ConvertLocalToUtc(date, new TimeOnly(10, 0), CairoTz), slots[0].StartUtc);
        Assert.Equal(BusinessTimeConverter.ConvertLocalToUtc(date, new TimeOnly(20, 0), CairoTz), slots[^1].StartUtc);
    }

    [Fact]
    public void CalculateSlots_BufferExtendsPastShiftEnd_Allows1330Excludes1345()
    {
        var date = new DateOnly(2026, 6, 1);
        var engine = CreateEngine(new DateTime(2026, 5, 30, 8, 0, 0, DateTimeKind.Utc));
        var workingHours = new[] { Shift(ProviderA, DayOfWeek.Monday, 10, 0, 14, 0) };

        var slots = engine.CalculateSlots(new SlotCalculationRequest(
            ProviderA, date, 30, 10, CairoTz, SlotQueryMode.Public, workingHours, [], []));

        Assert.Equal(BusinessTimeConverter.ConvertLocalToUtc(date, new TimeOnly(13, 30), CairoTz), slots[^1].StartUtc);
        Assert.DoesNotContain(slots, s => s.StartUtc == BusinessTimeConverter.ConvertLocalToUtc(date, new TimeOnly(13, 45), CairoTz));
    }

    [Fact]
    public void CalculateSlots_ExistingAppointments_RespectsBufferOverlapAndIgnoresCancelledAndNoShow()
    {
        var date = new DateOnly(2026, 6, 1);
        var engine = CreateEngine(new DateTime(2026, 5, 30, 8, 0, 0, DateTimeKind.Utc));
        var workingHours = new[] { Shift(ProviderA, DayOfWeek.Monday, 9, 0, 12, 0) };

        var apptStart = BusinessTimeConverter.ConvertLocalToUtc(date, new TimeOnly(10, 0), CairoTz);
        var apptBufferEnd = BusinessTimeConverter.ConvertLocalToUtc(date, new TimeOnly(10, 40), CairoTz);
        var cancelledStart = BusinessTimeConverter.ConvertLocalToUtc(date, new TimeOnly(11, 0), CairoTz);
        var noShowStart = BusinessTimeConverter.ConvertLocalToUtc(date, new TimeOnly(11, 30), CairoTz);

        var existing = new[]
        {
            new ExistingAppointmentSlot(Guid.NewGuid(), apptStart, apptBufferEnd, AppointmentStatus.Confirmed),
            new ExistingAppointmentSlot(Guid.NewGuid(), cancelledStart, cancelledStart.AddMinutes(30), AppointmentStatus.Cancelled),
            new ExistingAppointmentSlot(Guid.NewGuid(), noShowStart, noShowStart.AddMinutes(30), AppointmentStatus.NoShow)
        };

        var slotsWithBuffer = engine.CalculateSlots(new SlotCalculationRequest(
            ProviderA, date, 30, 10, CairoTz, SlotQueryMode.Public, workingHours, existing, []));

        // 09:30 + 30m + 10m buffer = 10:10 > 10:00 -> excluded; 10:30 < 10:40 -> excluded; 10:45 allowed; 11:00 & 11:30 allowed
        Assert.DoesNotContain(slotsWithBuffer, s => s.StartUtc == BusinessTimeConverter.ConvertLocalToUtc(date, new TimeOnly(9, 30), CairoTz));
        Assert.DoesNotContain(slotsWithBuffer, s => s.StartUtc == BusinessTimeConverter.ConvertLocalToUtc(date, new TimeOnly(10, 30), CairoTz));
        Assert.Contains(slotsWithBuffer, s => s.StartUtc == BusinessTimeConverter.ConvertLocalToUtc(date, new TimeOnly(10, 45), CairoTz));
        Assert.Contains(slotsWithBuffer, s => s.StartUtc == cancelledStart);
        Assert.Contains(slotsWithBuffer, s => s.StartUtc == noShowStart);

        var slotsZeroBuffer = engine.CalculateSlots(new SlotCalculationRequest(
            ProviderA, date, 30, 0, CairoTz, SlotQueryMode.Public, workingHours, existing, []));

        // 09:30 + 30m + 0m = 10:00 == apptStart (half-open) -> allowed
        Assert.Contains(slotsZeroBuffer, s => s.StartUtc == BusinessTimeConverter.ConvertLocalToUtc(date, new TimeOnly(9, 30), CairoTz));
    }

    [Fact]
    public void CalculateSlots_BlockedSlots_AppliesClinicAndProviderBlocksOnly()
    {
        var date = new DateOnly(2026, 6, 1);
        var engine = CreateEngine(new DateTime(2026, 5, 30, 8, 0, 0, DateTimeKind.Utc));
        var workingHours = new[] { Shift(ProviderA, DayOfWeek.Monday, 10, 0, 14, 0) };

        var blocks = new[]
        {
            new BlockedTimeSlot
            {
                Id = Guid.NewGuid(),
                ProviderId = null, // Clinic-wide 12:00-13:00
                StartUtc = BusinessTimeConverter.ConvertLocalToUtc(date, new TimeOnly(12, 0), CairoTz),
                EndUtc = BusinessTimeConverter.ConvertLocalToUtc(date, new TimeOnly(13, 0), CairoTz)
            },
            new BlockedTimeSlot
            {
                Id = Guid.NewGuid(),
                ProviderId = ProviderA, // ProviderA 10:30-11:00
                StartUtc = BusinessTimeConverter.ConvertLocalToUtc(date, new TimeOnly(10, 30), CairoTz),
                EndUtc = BusinessTimeConverter.ConvertLocalToUtc(date, new TimeOnly(11, 0), CairoTz)
            },
            new BlockedTimeSlot
            {
                Id = Guid.NewGuid(),
                ProviderId = ProviderB, // Another provider 13:00-14:00 -> must NOT affect ProviderA
                StartUtc = BusinessTimeConverter.ConvertLocalToUtc(date, new TimeOnly(13, 0), CairoTz),
                EndUtc = BusinessTimeConverter.ConvertLocalToUtc(date, new TimeOnly(14, 0), CairoTz)
            }
        };

        var slots = engine.CalculateSlots(new SlotCalculationRequest(
            ProviderA, date, 30, 0, CairoTz, SlotQueryMode.Public, workingHours, [], blocks));

        Assert.DoesNotContain(slots, s => s.StartUtc == BusinessTimeConverter.ConvertLocalToUtc(date, new TimeOnly(10, 30), CairoTz));
        Assert.DoesNotContain(slots, s => s.StartUtc == BusinessTimeConverter.ConvertLocalToUtc(date, new TimeOnly(12, 0), CairoTz));
        Assert.DoesNotContain(slots, s => s.StartUtc == BusinessTimeConverter.ConvertLocalToUtc(date, new TimeOnly(12, 45), CairoTz));
        Assert.Contains(slots, s => s.StartUtc == BusinessTimeConverter.ConvertLocalToUtc(date, new TimeOnly(13, 0), CairoTz));
    }

    [Fact]
    public void CalculateSlots_PublicMode_EnforcesHorizonAndLeadTime()
    {
        // Now = 2026-06-01 09:30 local Cairo (+03:00 => 06:30Z)
        var today = new DateOnly(2026, 6, 1);
        var nowUtc = BusinessTimeConverter.ConvertLocalToUtc(today, new TimeOnly(9, 30), CairoTz);
        var engine = CreateEngine(nowUtc);
        var workingHours = new[] { Shift(ProviderA, today.DayOfWeek, 9, 0, 12, 0) };

        var pastEx = Assert.Throws<DomainException>(() => engine.CalculateSlots(new SlotCalculationRequest(
            ProviderA, today.AddDays(-1), 30, 0, CairoTz, SlotQueryMode.Public, workingHours, [], [])));
        Assert.Equal("slot-unavailable", pastEx.Error.Code);
        Assert.Equal(422, pastEx.Error.Status);

        var beyondHorizonEx = Assert.Throws<DomainException>(() => engine.CalculateSlots(new SlotCalculationRequest(
            ProviderA, today.AddDays(61), 30, 0, CairoTz, SlotQueryMode.Public, workingHours, [], [])));
        Assert.Equal("slot-unavailable", beyondHorizonEx.Error.Code);

        var maxHorizonDate = today.AddDays(60);
        var maxHorizonHours = new[] { Shift(ProviderA, maxHorizonDate.DayOfWeek, 9, 0, 10, 0) };
        var maxHorizonSlots = engine.CalculateSlots(new SlotCalculationRequest(
            ProviderA, maxHorizonDate, 30, 0, CairoTz, SlotQueryMode.Public, maxHorizonHours, [], []));
        Assert.NotEmpty(maxHorizonSlots);

        var todaySlots = engine.CalculateSlots(new SlotCalculationRequest(
            ProviderA, today, 30, 0, CairoTz, SlotQueryMode.Public, workingHours, [], []));
        Assert.DoesNotContain(todaySlots, s => s.StartUtc == BusinessTimeConverter.ConvertLocalToUtc(today, new TimeOnly(10, 0), CairoTz));
        Assert.Contains(todaySlots, s => s.StartUtc == BusinessTimeConverter.ConvertLocalToUtc(today, new TimeOnly(10, 30), CairoTz));
    }

    [Fact]
    public void CalculateSlots_StaffMode_SupportsWalkInBackdateHorizonAndExcludeAppointmentId()
    {
        // Now = 2026-06-01 10:15 local Cairo
        var today = new DateOnly(2026, 6, 1);
        var nowUtc = BusinessTimeConverter.ConvertLocalToUtc(today, new TimeOnly(10, 15), CairoTz);
        var engine = CreateEngine(nowUtc);
        var workingHours = new[] { Shift(ProviderA, today.DayOfWeek, 9, 0, 12, 0) };

        var rescheduledId = Guid.NewGuid();
        var existing = new[]
        {
            new ExistingAppointmentSlot(
                rescheduledId,
                BusinessTimeConverter.ConvertLocalToUtc(today, new TimeOnly(10, 30), CairoTz),
                BusinessTimeConverter.ConvertLocalToUtc(today, new TimeOnly(11, 0), CairoTz),
                AppointmentStatus.Confirmed)
        };

        // 10 min ago = 10:05 (not aligned to 15m, let's check 10:00 which is 15 min ago -> allowed, 09:45 is 30m ago -> excluded)
        // Also test exact 10 min ago vs 16 min ago using SlotStepMinutes = 1
        var fineStepEngine = CreateEngine(nowUtc, new MawidFlowOptions { SlotStepMinutes = 1 });
        var fineSlots = fineStepEngine.CalculateSlots(new SlotCalculationRequest(
            ProviderA, today, 30, 0, CairoTz, SlotQueryMode.Staff, workingHours, existing, [], rescheduledId));

        Assert.Contains(fineSlots, s => s.StartUtc == nowUtc.AddMinutes(-10));
        Assert.DoesNotContain(fineSlots, s => s.StartUtc == nowUtc.AddMinutes(-16));
        Assert.Contains(fineSlots, s => s.StartUtc == BusinessTimeConverter.ConvertLocalToUtc(today, new TimeOnly(10, 30), CairoTz));

        var pastEx = Assert.Throws<DomainException>(() => engine.CalculateSlots(new SlotCalculationRequest(
            ProviderA, today.AddDays(-1), 30, 0, CairoTz, SlotQueryMode.Staff, workingHours, [], [])));
        Assert.Equal("slot-unavailable", pastEx.Error.Code);

        var beyondHorizonEx = Assert.Throws<DomainException>(() => engine.CalculateSlots(new SlotCalculationRequest(
            ProviderA, today.AddDays(366), 30, 0, CairoTz, SlotQueryMode.Staff, workingHours, [], [])));
        Assert.Equal("slot-unavailable", beyondHorizonEx.Error.Code);

        var maxHorizonDate = today.AddDays(365);
        var maxHorizonHours = new[] { Shift(ProviderA, maxHorizonDate.DayOfWeek, 9, 0, 10, 0) };
        var maxHorizonSlots = engine.CalculateSlots(new SlotCalculationRequest(
            ProviderA, maxHorizonDate, 30, 0, CairoTz, SlotQueryMode.Staff, maxHorizonHours, [], []));
        Assert.NotEmpty(maxHorizonSlots);
    }

    [Fact]
    public void ValidateSlot_ReturnsMatchingSlotOrThrowsSlotUnavailable()
    {
        var date = new DateOnly(2026, 6, 1);
        var engine = CreateEngine(new DateTime(2026, 5, 30, 8, 0, 0, DateTimeKind.Utc));
        var workingHours = new[] { Shift(ProviderA, DayOfWeek.Monday, 10, 0, 12, 0) };
        var blockedStart = BusinessTimeConverter.ConvertLocalToUtc(date, new TimeOnly(11, 0), CairoTz);
        var blocks = new[]
        {
            new BlockedTimeSlot
            {
                Id = Guid.NewGuid(),
                ProviderId = ProviderA,
                StartUtc = blockedStart,
                EndUtc = blockedStart.AddMinutes(30)
            }
        };

        var validStart = BusinessTimeConverter.ConvertLocalToUtc(date, new TimeOnly(10, 15), CairoTz);
        var validated = engine.ValidateSlot(new SlotValidationRequest(
            ProviderA, validStart, 30, 0, CairoTz, SlotQueryMode.Public, workingHours, [], blocks));
        Assert.Equal(validStart, validated.StartUtc);
        Assert.Equal(validStart.AddMinutes(30), validated.EndUtc);

        var unaligned = engine.ValidateSlotRequestExpectFail(ProviderA, validStart.AddMinutes(5), workingHours, blocks);
        Assert.Equal(422, unaligned.Error.Status);

        var blocked = engine.ValidateSlotRequestExpectFail(ProviderA, blockedStart, workingHours, blocks);
        Assert.Equal("slot-unavailable", blocked.Error.Code);

        var nonUtc = DateTime.SpecifyKind(validStart, DateTimeKind.Unspecified);
        var nonUtcEx = engine.ValidateSlotRequestExpectFail(ProviderA, nonUtc, workingHours, blocks);
        Assert.Equal("slot-unavailable", nonUtcEx.Error.Code);
    }

    [Fact]
    public void CalculateSlots_CairoSpringForwardGap_Yields7UniqueSlotsWithoutDuplicates()
    {
        var date = new DateOnly(2026, 4, 24);
        var engine = CreateEngine(new DateTime(2026, 4, 20, 8, 0, 0, DateTimeKind.Utc));
        var workingHours = new[] { Shift(ProviderA, date.DayOfWeek, 0, 0, 3, 0) };

        var slots = engine.CalculateSlots(new SlotCalculationRequest(
            ProviderA, date, 30, 0, CairoTz, SlotQueryMode.Public, workingHours, [], []));

        Assert.Equal(7, slots.Count);
        Assert.Equal(slots.Count, slots.Select(s => s.StartUtc).Distinct().Count());
        Assert.Equal(new DateTime(2026, 4, 23, 22, 0, 0, DateTimeKind.Utc), slots[0].StartUtc);
        Assert.Equal(new DateTime(2026, 4, 23, 23, 30, 0, DateTimeKind.Utc), slots[^1].StartUtc);
    }

    [Fact]
    public void CalculateSlots_CairoShiftWhollyInsideSpringForwardGap_YieldsZeroSlots()
    {
        var date = new DateOnly(2026, 4, 24);
        var engine = CreateEngine(new DateTime(2026, 4, 20, 8, 0, 0, DateTimeKind.Utc));
        var workingHours = new[] { Shift(ProviderA, date.DayOfWeek, 0, 0, 0, 45) };

        var slots = engine.CalculateSlots(new SlotCalculationRequest(
            ProviderA, date, 30, 0, CairoTz, SlotQueryMode.Public, workingHours, [], []));

        Assert.Empty(slots);
    }

    [Fact]
    public void CalculateSlots_CairoFallBackAmbiguousHour_Yields6UniqueSlotsWithoutDuplicates()
    {
        var date = new DateOnly(2026, 10, 29);
        var engine = CreateEngine(new DateTime(2026, 10, 25, 8, 0, 0, DateTimeKind.Utc));
        var workingHours = new[] { Shift(ProviderA, date.DayOfWeek, 22, 0, 23, 45) };

        var slots = engine.CalculateSlots(new SlotCalculationRequest(
            ProviderA, date, 30, 0, CairoTz, SlotQueryMode.Public, workingHours, [], []));

        Assert.Equal(6, slots.Count);
        Assert.Equal(slots.Count, slots.Select(s => s.StartUtc).Distinct().Count());
        Assert.Equal(new DateTime(2026, 10, 29, 19, 0, 0, DateTimeKind.Utc), slots[0].StartUtc);
        Assert.Equal(new DateTime(2026, 10, 29, 20, 15, 0, DateTimeKind.Utc), slots[^1].StartUtc);
    }

    [Theory]
    [InlineData(2026, 4, 24, 10, 0, 14, 0, 2026, 4, 24, 7, 0)]
    [InlineData(2026, 10, 29, 22, 0, 23, 45, 2026, 10, 29, 19, 0)]
    public void CalculateSlots_AsiaRiyadh_UsesConsistentPlusThreeOffset(
        int year, int month, int day, int startH, int startM, int endH, int endM,
        int expectedStartY, int expectedStartMo, int expectedStartD, int expectedStartH, int expectedStartMi)
    {
        var date = new DateOnly(year, month, day);
        var engine = CreateEngine(new DateTime(year, month, day - 2, 8, 0, 0, DateTimeKind.Utc));
        var workingHours = new[] { Shift(ProviderA, date.DayOfWeek, startH, startM, endH, endM) };

        var slots = engine.CalculateSlots(new SlotCalculationRequest(
            ProviderA, date, 30, 0, RiyadhTz, SlotQueryMode.Public, workingHours, [], []));

        Assert.NotEmpty(slots);
        Assert.Equal(new DateTime(expectedStartY, expectedStartMo, expectedStartD, expectedStartH, expectedStartMi, 0, DateTimeKind.Utc), slots[0].StartUtc);
    }

    [Fact]
    public void CalculateSlots_IgnoresOtherProvidersWorkingHours()
    {
        var date = new DateOnly(2026, 6, 15);
        var engine = CreateEngine(new DateTime(2026, 6, 14, 8, 0, 0, DateTimeKind.Utc));
        var workingHours = new[]
        {
            Shift(ProviderA, date.DayOfWeek, 10, 0, 11, 0),
            Shift(ProviderB, date.DayOfWeek, 14, 0, 16, 0)
        };

        var slots = engine.CalculateSlots(new SlotCalculationRequest(
            ProviderA, date, 30, 0, CairoTz, SlotQueryMode.Public, workingHours, [], []));

        Assert.Equal(3, slots.Count);
        Assert.All(slots, s => Assert.InRange(
            s.StartUtc,
            new DateTime(2026, 6, 15, 7, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 6, 15, 7, 30, 0, DateTimeKind.Utc)));
    }
}

internal static class SlotValidationTestExtensions
{
    public static DomainException ValidateSlotRequestExpectFail(
        this SlotCalculationEngine engine,
        Guid providerId,
        DateTime startUtc,
        IReadOnlyList<WorkingHour> workingHours,
        IReadOnlyList<BlockedTimeSlot> blocks) =>
        Assert.Throws<DomainException>(() => engine.ValidateSlot(new SlotValidationRequest(
            providerId,
            startUtc,
            30,
            0,
            TimeZoneInfo.FindSystemTimeZoneById("Africa/Cairo"),
            SlotQueryMode.Public,
            workingHours,
            [],
            blocks)));
}
