using MawidFlow.Domain.Enums;

namespace MawidFlow.Application.Booking;

/// <summary>
/// Public request payload to create a new appointment booking (<c>POST /api/public/bookings</c>).
/// </summary>
public sealed record CreatePublicBookingRequest(
    Guid ServiceId,
    Guid ProviderId,
    DateTime StartUtc,
    string FullName,
    string PhoneCountryCode,
    string PhoneNational,
    string? Email,
    string PreferredLocale);

/// <summary>
/// Response returned after successfully creating a public appointment booking.
/// </summary>
public sealed record CreatePublicBookingResponse(
    string ReferenceCode,
    AppointmentStatus Status,
    DateTime StartUtc,
    DateTime EndUtc,
    string ServiceNameAr,
    string ServiceNameEn,
    string ProviderNameAr,
    string ProviderNameEn,
    decimal Price,
    string Currency,
    string TimeZoneId,
    string WhatsAppUrl);

/// <summary>
/// Public request payload to look up an appointment by reference code and phone suffix (<c>POST /api/public/bookings/lookup</c>).
/// </summary>
public sealed record LookupPublicBookingRequest(
    string ReferenceCode,
    string PhoneLast4);

/// <summary>
/// Public booking summary returned on a verified lookup, with masked customer phone and cancellation eligibility.
/// </summary>
public sealed record PublicBookingLookupResponse(
    string ReferenceCode,
    AppointmentStatus Status,
    DateTime StartUtc,
    DateTime EndUtc,
    string ServiceNameAr,
    string ServiceNameEn,
    string ProviderNameAr,
    string ProviderNameEn,
    decimal Price,
    string Currency,
    string TimeZoneId,
    string MaskedPhone,
    bool CanCancel,
    DateTime CancelDeadlineUtc);

/// <summary>
/// Public request payload to self-cancel an appointment (<c>POST /api/public/bookings/{referenceCode}/cancel</c>).
/// </summary>
public sealed record CancelPublicBookingRequest(
    string PhoneLast4,
    string? Reason);

/// <summary>
/// Response returned after a successful public self-cancellation.
/// </summary>
public sealed record CancelPublicBookingResponse(
    string ReferenceCode,
    AppointmentStatus Status,
    DateTime CancelledAtUtc);
