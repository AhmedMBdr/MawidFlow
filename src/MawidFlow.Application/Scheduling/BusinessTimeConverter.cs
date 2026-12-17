namespace MawidFlow.Application.Scheduling;

public static class BusinessTimeConverter
{
    public static DateTime ConvertLocalToUtc(DateOnly date, TimeOnly localTime, TimeZoneInfo businessTimeZone)
    {
        var local = date.ToDateTime(localTime, DateTimeKind.Unspecified);

        if (businessTimeZone.IsInvalidTime(local))
        {
            while (businessTimeZone.IsInvalidTime(local))
            {
                local = local.AddMinutes(1);
            }

            return TimeZoneInfo.ConvertTimeToUtc(local, businessTimeZone);
        }

        if (businessTimeZone.IsAmbiguousTime(local))
        {
            var earlierOffset = businessTimeZone.GetAmbiguousTimeOffsets(local).Max();
            return new DateTimeOffset(local, earlierOffset).UtcDateTime;
        }

        return TimeZoneInfo.ConvertTimeToUtc(local, businessTimeZone);
    }

    public static DateOnly ToBusinessLocalDate(DateTime utcInstant, TimeZoneInfo businessTimeZone)
    {
        if (utcInstant.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException("UTC instant must have DateTimeKind.Utc.", nameof(utcInstant));
        }

        var local = TimeZoneInfo.ConvertTimeFromUtc(utcInstant, businessTimeZone);
        return DateOnly.FromDateTime(local);
    }
}
