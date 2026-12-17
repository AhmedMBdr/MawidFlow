using System.Globalization;
using MawidFlow.Domain.Common;
using MawidFlow.Domain.Entities;

namespace MawidFlow.Application.Catalog;

/// <summary>
/// Coordinates reading and atomic weekly replacement of provider split-shift working hours (FR-021).
/// </summary>
public sealed class WorkingHoursService(IWorkingHoursStore store) : IWorkingHoursService
{
    public async Task<WorkingHoursResponse> GetAsync(Guid providerId, CancellationToken ct = default)
    {
        var rows = await store.GetByProviderAsync(providerId, ct)
            ?? throw new DomainException(DomainErrors.NotFound());

        return BuildResponse(rows);
    }

    public async Task<WorkingHoursResponse> ReplaceAsync(
        Guid providerId,
        UpdateWorkingHoursRequest request,
        CancellationToken ct = default)
    {
        var rows = new List<WorkingHour>();

        foreach (var day in request.Days)
        {
            foreach (var interval in day.Intervals)
            {
                if (!WorkingHoursValidator.TryParseStrictHourMinute(interval.StartTime, out var start)
                    || !WorkingHoursValidator.TryParseStrictHourMinute(interval.EndTime, out var end))
                {
                    throw new DomainException(DomainErrors.ValidationFailed());
                }

                rows.Add(new WorkingHour
                {
                    Id = EntityId.New(),
                    ProviderId = providerId,
                    DayOfWeek = (short)day.DayOfWeek,
                    StartTime = start,
                    EndTime = end
                });
            }
        }

        rows.Sort((a, b) =>
        {
            var dayCmp = a.DayOfWeek.CompareTo(b.DayOfWeek);
            return dayCmp != 0 ? dayCmp : a.StartTime.CompareTo(b.StartTime);
        });

        var replaced = await store.ReplaceWeekAsync(providerId, rows, ct);
        if (!replaced)
        {
            throw new DomainException(DomainErrors.NotFound());
        }

        return BuildResponse(rows);
    }

    private static WorkingHoursResponse BuildResponse(IReadOnlyList<WorkingHour> rows)
    {
        var byDay = rows
            .GroupBy(r => (int)r.DayOfWeek)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyList<WorkingHourIntervalDto>)g
                    .OrderBy(r => r.StartTime)
                    .Select(r => new WorkingHourIntervalDto(
                        r.StartTime.ToString("HH:mm", CultureInfo.InvariantCulture),
                        r.EndTime.ToString("HH:mm", CultureInfo.InvariantCulture)))
                    .ToArray());

        var days = new WorkingHourDayDto[7];
        for (var day = 0; day < 7; day++)
        {
            var intervals = byDay.TryGetValue(day, out var list)
                ? list
                : Array.Empty<WorkingHourIntervalDto>();
            days[day] = new WorkingHourDayDto(day, intervals);
        }

        return new WorkingHoursResponse(days);
    }
}
