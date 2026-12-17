namespace MawidFlow.Application.Booking;

public sealed record ContactInfo(
    string FullName,
    string PhoneCountryCode,
    string PhoneNational,
    string? Email,
    string PreferredLocale);
