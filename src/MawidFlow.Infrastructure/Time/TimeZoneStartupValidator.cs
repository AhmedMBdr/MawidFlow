using MawidFlow.Application.Common.Ports;

namespace MawidFlow.Infrastructure.Time;

public sealed class TimeZoneStartupValidator : ITimeZoneValidator
{
    public bool IsValidIanaTimeZone(string timeZoneId) =>
        !string.IsNullOrWhiteSpace(timeZoneId) &&
        TimeZoneInfo.TryFindSystemTimeZoneById(timeZoneId, out _);

    public TimeZoneInfo ResolveOrThrow(string timeZoneId)
    {
        if (string.IsNullOrWhiteSpace(timeZoneId))
        {
            throw new InvalidOperationException($"Invalid IANA time zone ID '{timeZoneId}'.");
        }

        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            throw new InvalidOperationException($"Invalid IANA time zone ID '{timeZoneId}'.", ex);
        }
    }
}
