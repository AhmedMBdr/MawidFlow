using MawidFlow.Application.Scheduling;
using Xunit;

namespace MawidFlow.UnitTests.Application;

public sealed class BusinessTimeConverterTests
{
    private static readonly TimeZoneInfo CairoTz = TimeZoneInfo.FindSystemTimeZoneById("Africa/Cairo");
    private static readonly TimeZoneInfo RiyadhTz = TimeZoneInfo.FindSystemTimeZoneById("Asia/Riyadh");

    [Theory]
    [InlineData(2026, 4, 23, 10, 0, 2026, 4, 23, 8, 0)]   // Pre-DST standard (+02:00)
    [InlineData(2026, 4, 24, 0, 0, 2026, 4, 23, 22, 0)]   // Spring-forward gap start -> 01:00+03
    [InlineData(2026, 4, 24, 0, 30, 2026, 4, 23, 22, 0)]  // Mid-gap -> 01:00+03
    [InlineData(2026, 4, 24, 10, 0, 2026, 4, 24, 7, 0)]   // Post-spring daylight (+03:00)
    [InlineData(2026, 10, 29, 23, 0, 2026, 10, 29, 20, 0)] // Ambiguous -> earlier UTC (+03:00)
    [InlineData(2026, 10, 29, 23, 30, 2026, 10, 29, 20, 30)] // Ambiguous -> earlier UTC (+03:00)
    [InlineData(2026, 10, 30, 10, 0, 2026, 10, 30, 8, 0)]  // Post-fall standard (+02:00)
    public void ConvertLocalToUtc_AfricaCairo_HandlesStandardDstGapAndAmbiguousTimes(
        int localYear, int localMonth, int localDay, int localHour, int localMinute,
        int expectedYear, int expectedMonth, int expectedDay, int expectedHour, int expectedMinute)
    {
        var date = new DateOnly(localYear, localMonth, localDay);
        var time = new TimeOnly(localHour, localMinute);
        var expected = new DateTime(expectedYear, expectedMonth, expectedDay, expectedHour, expectedMinute, 0, DateTimeKind.Utc);

        var actual = BusinessTimeConverter.ConvertLocalToUtc(date, time, CairoTz);

        Assert.Equal(DateTimeKind.Utc, actual.Kind);
        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(2026, 4, 24, 10, 0, 2026, 4, 24, 7, 0)]
    [InlineData(2026, 10, 29, 23, 30, 2026, 10, 29, 20, 30)]
    public void ConvertLocalToUtc_AsiaRiyadh_UsesFixedPlusThreeOffsetYearRound(
        int localYear, int localMonth, int localDay, int localHour, int localMinute,
        int expectedYear, int expectedMonth, int expectedDay, int expectedHour, int expectedMinute)
    {
        var date = new DateOnly(localYear, localMonth, localDay);
        var time = new TimeOnly(localHour, localMinute);
        var expected = new DateTime(expectedYear, expectedMonth, expectedDay, expectedHour, expectedMinute, 0, DateTimeKind.Utc);

        var actual = BusinessTimeConverter.ConvertLocalToUtc(date, time, RiyadhTz);

        Assert.Equal(DateTimeKind.Utc, actual.Kind);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void ToBusinessLocalDate_CairoMidnightBoundary_ReturnsNextLocalDate()
    {
        var utcInstant = new DateTime(2026, 12, 31, 22, 30, 0, DateTimeKind.Utc);

        var localDate = BusinessTimeConverter.ToBusinessLocalDate(utcInstant, CairoTz);

        Assert.Equal(new DateOnly(2027, 1, 1), localDate);
    }

    [Theory]
    [InlineData(DateTimeKind.Unspecified)]
    [InlineData(DateTimeKind.Local)]
    public void ToBusinessLocalDate_NonUtcDateTime_ThrowsArgumentException(DateTimeKind kind)
    {
        var nonUtc = new DateTime(2026, 5, 1, 10, 0, 0, kind);

        Assert.Throws<ArgumentException>(() => BusinessTimeConverter.ToBusinessLocalDate(nonUtc, CairoTz));
    }
}
