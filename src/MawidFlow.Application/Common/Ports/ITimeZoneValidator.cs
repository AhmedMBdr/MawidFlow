namespace MawidFlow.Application.Common.Ports;

public interface ITimeZoneValidator
{
    bool IsValidIanaTimeZone(string timeZoneId);
    TimeZoneInfo ResolveOrThrow(string timeZoneId);
}
