using MawidFlow.Application.Catalog;
using Xunit;

namespace MawidFlow.UnitTests.Catalog;

[Trait("Category", "CatalogAndSettings")]
public sealed class WorkingHoursValidatorTests
{
    private readonly WorkingHoursValidator _validator = new();

    [Fact]
    public void Validate_ValidSplitShiftsAndUpToFourIntervals_Passes()
    {
        var request = new UpdateWorkingHoursRequest(
        [
            new WorkingHourDayDto(0,
            [
                new WorkingHourIntervalDto("10:00", "14:00"),
                new WorkingHourIntervalDto("17:00", "21:00")
            ]),
            new WorkingHourDayDto(1,
            [
                new WorkingHourIntervalDto("08:00", "10:00"),
                new WorkingHourIntervalDto("10:30", "12:30"),
                new WorkingHourIntervalDto("14:00", "16:00"),
                new WorkingHourIntervalDto("18:00", "20:00")
            ]),
            new WorkingHourDayDto(5, [])
        ]);

        var result = _validator.Validate(request);

        Assert.True(result.IsValid);
    }

    [Fact]
    public void Validate_TouchingNonOverlappingIntervals_Passes()
    {
        var request = new UpdateWorkingHoursRequest(
        [
            new WorkingHourDayDto(0,
            [
                new WorkingHourIntervalDto("10:00", "12:00"),
                new WorkingHourIntervalDto("12:00", "14:00")
            ])
        ]);

        var result = _validator.Validate(request);

        Assert.True(result.IsValid);
    }

    [Fact]
    public void Validate_OverlappingIntervalsOnSunday_FailsWithDaysSundayAndIntervalsOverlap()
    {
        var request = new UpdateWorkingHoursRequest(
        [
            new WorkingHourDayDto(0,
            [
                new WorkingHourIntervalDto("10:00", "14:00"),
                new WorkingHourIntervalDto("13:00", "18:00")
            ])
        ]);

        var result = _validator.Validate(request);

        Assert.False(result.IsValid);
        var error = Assert.Single(result.Errors, e => e.PropertyName == "days.sunday");
        Assert.Equal("INTERVALS_OVERLAP", error.ErrorMessage);
    }

    [Fact]
    public void Validate_FiveIntervalsOnMonday_FailsWithDaysMondayAndMaxIntervalsPerDay4()
    {
        var request = new UpdateWorkingHoursRequest(
        [
            new WorkingHourDayDto(1,
            [
                new WorkingHourIntervalDto("08:00", "09:00"),
                new WorkingHourIntervalDto("10:00", "11:00"),
                new WorkingHourIntervalDto("12:00", "13:00"),
                new WorkingHourIntervalDto("14:00", "15:00"),
                new WorkingHourIntervalDto("16:00", "17:00")
            ])
        ]);

        var result = _validator.Validate(request);

        Assert.False(result.IsValid);
        var error = Assert.Single(result.Errors, e => e.PropertyName == "days.monday");
        Assert.Equal("MAX_INTERVALS_PER_DAY_4", error.ErrorMessage);
    }

    [Theory]
    [InlineData(2, "days.tuesday", "14:00", "14:00")]
    [InlineData(3, "days.wednesday", "15:00", "14:00")]
    public void Validate_EndTimeBeforeOrEqualStart_FailsWithEndTimeBeforeStart(
        int dayOfWeek,
        string expectedProperty,
        string start,
        string end)
    {
        var request = new UpdateWorkingHoursRequest(
        [
            new WorkingHourDayDto(dayOfWeek, [new WorkingHourIntervalDto(start, end)])
        ]);

        var result = _validator.Validate(request);

        Assert.False(result.IsValid);
        var error = Assert.Single(result.Errors, e => e.PropertyName == expectedProperty);
        Assert.Equal("END_TIME_BEFORE_START", error.ErrorMessage);
    }

    [Theory]
    [InlineData("10:00:30", "14:00")]
    [InlineData("9:00", "14:00")]
    [InlineData("10:00", "24:00")]
    [InlineData("", "14:00")]
    public void Validate_InvalidTimeFormat_FailsWithTimeFormatInvalid(string start, string end)
    {
        var request = new UpdateWorkingHoursRequest(
        [
            new WorkingHourDayDto(4, [new WorkingHourIntervalDto(start, end)])
        ]);

        var result = _validator.Validate(request);

        Assert.False(result.IsValid);
        var error = Assert.Single(result.Errors, e => e.PropertyName == "days.thursday");
        Assert.Equal("TIME_FORMAT_INVALID", error.ErrorMessage);
    }

    [Fact]
    public void Validate_DuplicateDayOfWeek_FailsWithDuplicateDayOfWeek()
    {
        var request = new UpdateWorkingHoursRequest(
        [
            new WorkingHourDayDto(0, [new WorkingHourIntervalDto("09:00", "12:00")]),
            new WorkingHourDayDto(0, [new WorkingHourIntervalDto("14:00", "17:00")])
        ]);

        var result = _validator.Validate(request);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.ErrorMessage == "DUPLICATE_DAY_OF_WEEK");
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(7)]
    public void Validate_DayOfWeekOutOfRange_FailsWithDayOfWeekInvalid(int dayOfWeek)
    {
        var request = new UpdateWorkingHoursRequest(
        [
            new WorkingHourDayDto(dayOfWeek, [new WorkingHourIntervalDto("09:00", "12:00")])
        ]);

        var result = _validator.Validate(request);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.ErrorMessage == "DAY_OF_WEEK_INVALID");
    }
}
