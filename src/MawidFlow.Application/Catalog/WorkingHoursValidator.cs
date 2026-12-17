using System.Globalization;
using FluentValidation;
using FluentValidation.Results;

namespace MawidFlow.Application.Catalog;

/// <summary>
/// Validates <see cref="UpdateWorkingHoursRequest"/> payloads per FR-021 and SRS §8.2.
/// </summary>
public sealed class WorkingHoursValidator : AbstractValidator<UpdateWorkingHoursRequest>
{
    private const int MaxIntervalsPerDay = 4;

    private static readonly string[] DayNames =
    [
        "sunday",
        "monday",
        "tuesday",
        "wednesday",
        "thursday",
        "friday",
        "saturday"
    ];

    public WorkingHoursValidator()
    {
        RuleFor(x => x.Days).Custom((days, context) =>
        {
            if (days is null)
            {
                context.AddFailure(new ValidationFailure("Days", "REQUIRED"));
                return;
            }

            var seenDays = new HashSet<int>();

            foreach (var day in days)
            {
                if (day is null || day.DayOfWeek is < 0 or > 6)
                {
                    context.AddFailure(new ValidationFailure("Days", "DAY_OF_WEEK_INVALID"));
                    continue;
                }

                if (!seenDays.Add(day.DayOfWeek))
                {
                    context.AddFailure(new ValidationFailure("Days", "DUPLICATE_DAY_OF_WEEK"));
                    continue;
                }

                var dayProperty = $"days.{DayNames[day.DayOfWeek]}";

                if (day.Intervals is null)
                {
                    context.AddFailure(new ValidationFailure(dayProperty, "REQUIRED"));
                    continue;
                }

                if (day.Intervals.Count > MaxIntervalsPerDay)
                {
                    context.AddFailure(new ValidationFailure(dayProperty, "MAX_INTERVALS_PER_DAY_4"));
                    continue;
                }

                var parsedIntervals = new List<(TimeOnly Start, TimeOnly End)>(day.Intervals.Count);

                foreach (var interval in day.Intervals)
                {
                    if (interval is null
                        || !TryParseStrictHourMinute(interval.StartTime, out var start)
                        || !TryParseStrictHourMinute(interval.EndTime, out var end))
                    {
                        context.AddFailure(new ValidationFailure(dayProperty, "TIME_FORMAT_INVALID"));
                        continue;
                    }

                    if (end <= start)
                    {
                        context.AddFailure(new ValidationFailure(dayProperty, "END_TIME_BEFORE_START"));
                        continue;
                    }

                    parsedIntervals.Add((start, end));
                }

                if (parsedIntervals.Count > 1)
                {
                    parsedIntervals.Sort((a, b) =>
                    {
                        var cmp = a.Start.CompareTo(b.Start);
                        return cmp != 0 ? cmp : a.End.CompareTo(b.End);
                    });

                    for (var i = 1; i < parsedIntervals.Count; i++)
                    {
                        if (parsedIntervals[i].Start < parsedIntervals[i - 1].End)
                        {
                            context.AddFailure(new ValidationFailure(dayProperty, "INTERVALS_OVERLAP"));
                            break;
                        }
                    }
                }
            }
        });
    }

    internal static bool TryParseStrictHourMinute(string? value, out TimeOnly time)
    {
        if (value is { Length: 5 }
            && TimeOnly.TryParseExact(value, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out time))
        {
            return true;
        }

        time = default;
        return false;
    }
}
