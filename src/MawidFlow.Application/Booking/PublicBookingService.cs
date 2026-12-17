using System.Globalization;
using MawidFlow.Application.Common.Options;
using MawidFlow.Application.Common.Ports;
using MawidFlow.Application.Scheduling;
using MawidFlow.Application.Settings;
using MawidFlow.Domain.Common;
using MawidFlow.Domain.Enums;
using MawidFlow.Domain.ValueRules;

namespace MawidFlow.Application.Booking;

/// <summary>
/// Application orchestration service for public booking creation, lookup, and self-cancellation.
/// </summary>
public interface IPublicBookingService
{
    Task<CreatePublicBookingResponse> CreateAsync(
        CreatePublicBookingRequest request,
        string? idempotencyKey,
        CancellationToken ct = default);

    Task<PublicBookingLookupResponse> LookupAsync(
        LookupPublicBookingRequest request,
        CancellationToken ct = default);

    Task<CancelPublicBookingResponse> CancelAsync(
        string referenceCode,
        CancelPublicBookingRequest request,
        CancellationToken ct = default);
}

/// <summary>
/// Coordinates idempotency, collision retries, slot-conflict alternatives, lockout protection,
/// and post-commit email queue dispatch for public appointment operations.
/// </summary>
public sealed class PublicBookingService(
    IPublicBookingStore bookingStore,
    IAlternativeSlotFinder alternativeSlotFinder,
    IBookingIdempotencyStore idempotencyStore,
    IManageLookupLockoutStore lockoutStore,
    IBusinessSettingsService settingsService,
    ITimeZoneValidator timeZoneValidator,
    IReferenceCodeGenerator referenceCodeGenerator,
    INotificationQueue notificationQueue,
    TimeProvider timeProvider,
    MawidFlowOptions options) : IPublicBookingService
{
    private const int MaxReferenceCodeAttempts = 5;
    private const int MaxIdempotencyKeyLength = 128;

    // Single shared 404 error guarantees identical lookup/cancel ProblemDetails payloads (FR-016).
    private static readonly DomainError BookingNotFoundError = DomainErrors.NotFound("Booking not found.");

    public async Task<CreatePublicBookingResponse> CreateAsync(
        CreatePublicBookingRequest request,
        string? idempotencyKey,
        CancellationToken ct = default)
    {
        var normalizedIdempotencyKey = string.IsNullOrWhiteSpace(idempotencyKey)
            ? null
            : idempotencyKey.Trim();

        if (normalizedIdempotencyKey is { Length: > MaxIdempotencyKeyLength })
        {
            throw new DomainException(DomainErrors.ValidationFailed(
                new Dictionary<string, string[]> { ["idempotencyKey"] = ["LENGTH_MAX_128"] },
                "Idempotency-Key header must not exceed 128 characters."));
        }

        if (normalizedIdempotencyKey is not null
            && idempotencyStore.TryGet(normalizedIdempotencyKey, out var cachedResponse)
            && cachedResponse is not null)
        {
            return cachedResponse;
        }

        var startUtc = request.StartUtc.Kind switch
        {
            DateTimeKind.Utc => request.StartUtc,
            DateTimeKind.Local => request.StartUtc.ToUniversalTime(),
            _ => throw new DomainException(DomainErrors.SlotUnavailable("Start time must specify a UTC or local timezone kind."))
        };

        var customerFullName = request.FullName.Trim();
        var customerPhoneNormalized = PhoneNormalizer.Normalize(request.PhoneCountryCode, request.PhoneNational);
        var customerEmail = string.IsNullOrWhiteSpace(request.Email) ? null : request.Email.Trim();

        var settings = await settingsService.GetCurrentAsync(ct);
        var businessTimeZone = timeZoneValidator.ResolveOrThrow(settings.TimeZoneId);
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;

        var refCodeAttempts = 0;
        var customerCollisionRetried = false;
        string? referenceCode = null;
        PublicBookingCommitResult commitResult;

        while (true)
        {
            referenceCode ??= referenceCodeGenerator.Generate(nowUtc, businessTimeZone);
            var manageUrl = BuildManageUrl(options.PublicBaseUrl, referenceCode);

            try
            {
                commitResult = await bookingStore.CreatePublicBookingAttemptAsync(
                    new PublicBookingAttemptInput(
                        request.ServiceId,
                        request.ProviderId,
                        startUtc,
                        referenceCode,
                        customerFullName,
                        customerPhoneNormalized,
                        customerEmail,
                        request.PreferredLocale,
                        settings,
                        businessTimeZone,
                        manageUrl,
                        nowUtc),
                    ct);
                break;
            }
            catch (ReferenceCodeCollisionException ex)
            {
                refCodeAttempts++;
                if (refCodeAttempts >= MaxReferenceCodeAttempts)
                {
                    throw new InvalidOperationException(
                        $"Failed to allocate a unique booking reference code after {MaxReferenceCodeAttempts} attempts.",
                        ex);
                }

                referenceCode = null;
            }
            catch (CustomerPhoneCollisionException)
            {
                if (customerCollisionRetried)
                {
                    throw new ConcurrencyConflictException();
                }

                customerCollisionRetried = true;
            }
            catch (SlotConflictException)
            {
                var alternatives = await alternativeSlotFinder.FindAlternativesAsync(
                    request.ServiceId,
                    request.ProviderId,
                    startUtc,
                    businessTimeZone,
                    SlotQueryMode.Public,
                    excludeAppointmentId: null,
                    ct: ct);

                throw new DomainException(DomainErrors.SlotConflict(alternatives));
            }
        }

        if (commitResult.EmailNotificationId.HasValue)
        {
            await notificationQueue.EnqueueAsync(commitResult.EmailNotificationId.Value, ct);
        }

        var whatsAppUrl = BuildClinicWhatsAppUrl(
            settings,
            businessTimeZone,
            request.PreferredLocale,
            commitResult);

        var response = new CreatePublicBookingResponse(
            commitResult.ReferenceCode,
            commitResult.Status,
            commitResult.StartUtc,
            commitResult.EndUtc,
            commitResult.ServiceNameAr,
            commitResult.ServiceNameEn,
            commitResult.ProviderNameAr,
            commitResult.ProviderNameEn,
            commitResult.Price,
            settings.Currency,
            settings.TimeZoneId,
            whatsAppUrl);

        if (normalizedIdempotencyKey is not null)
        {
            idempotencyStore.Set(normalizedIdempotencyKey, response);
        }

        return response;
    }

    public async Task<PublicBookingLookupResponse> LookupAsync(
        LookupPublicBookingRequest request,
        CancellationToken ct = default)
    {
        var normalizedCode = request.ReferenceCode.Trim().ToUpperInvariant();
        EnsureNotLockedOut(normalizedCode);

        var record = await bookingStore.FindForLookupAsync(normalizedCode, ct);
        if (record is null
            || !string.Equals(
                PhoneNormalizer.ExtractLast4(record.CustomerPhoneNormalized),
                request.PhoneLast4.Trim(),
                StringComparison.Ordinal))
        {
            lockoutStore.RecordFailure(normalizedCode);
            throw new DomainException(BookingNotFoundError);
        }

        lockoutStore.Reset(normalizedCode);

        var settings = await settingsService.GetCurrentAsync(ct);
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        var cancelDeadlineUtc = record.StartUtc.AddHours(-settings.CancellationCutoffHours);
        var canCancel = record.Status is AppointmentStatus.Pending or AppointmentStatus.Confirmed
                        && nowUtc <= cancelDeadlineUtc;

        return new PublicBookingLookupResponse(
            record.ReferenceCode,
            record.Status,
            record.StartUtc,
            record.EndUtc,
            record.ServiceNameAr,
            record.ServiceNameEn,
            record.ProviderNameAr,
            record.ProviderNameEn,
            record.Price,
            settings.Currency,
            settings.TimeZoneId,
            ContactMasker.MaskPhone(record.CustomerPhoneNormalized),
            canCancel,
            cancelDeadlineUtc);
    }

    public async Task<CancelPublicBookingResponse> CancelAsync(
        string referenceCode,
        CancelPublicBookingRequest request,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(referenceCode))
        {
            throw new DomainException(BookingNotFoundError);
        }

        var normalizedCode = referenceCode.Trim().ToUpperInvariant();
        EnsureNotLockedOut(normalizedCode);

        var settings = await settingsService.GetCurrentAsync(ct);
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        var manageUrl = BuildManageUrl(options.PublicBaseUrl, normalizedCode);

        var commitResult = await bookingStore.CancelPublicBookingAsync(
            new PublicCancelCommand(
                normalizedCode,
                request.PhoneLast4.Trim(),
                request.Reason,
                settings,
                manageUrl,
                nowUtc),
            ct);

        if (commitResult is null)
        {
            lockoutStore.RecordFailure(normalizedCode);
            throw new DomainException(BookingNotFoundError);
        }

        lockoutStore.Reset(normalizedCode);

        if (commitResult.EmailNotificationId.HasValue)
        {
            await notificationQueue.EnqueueAsync(commitResult.EmailNotificationId.Value, ct);
        }

        return new CancelPublicBookingResponse(
            commitResult.ReferenceCode,
            commitResult.Status,
            commitResult.CancelledAtUtc);
    }

    private void EnsureNotLockedOut(string normalizedCode)
    {
        if (lockoutStore.TryGetLockoutRemaining(normalizedCode, out var remaining))
        {
            throw new RateLimitedException((int)Math.Ceiling(remaining.TotalSeconds));
        }
    }

    private static string BuildManageUrl(string publicBaseUrl, string referenceCode) =>
        string.IsNullOrWhiteSpace(publicBaseUrl)
            ? $"/manage/{referenceCode}"
            : $"{publicBaseUrl.TrimEnd('/')}/manage/{referenceCode}";

    private static string BuildClinicWhatsAppUrl(
        BusinessSettingsSnapshot settings,
        TimeZoneInfo businessTimeZone,
        string locale,
        PublicBookingCommitResult commitResult)
    {
        var startLocal = TimeZoneInfo.ConvertTimeFromUtc(commitResult.StartUtc, businessTimeZone)
            .ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

        var isArabic = locale == "ar";
        var serviceName = isArabic ? commitResult.ServiceNameAr : commitResult.ServiceNameEn;
        var providerName = isArabic ? commitResult.ProviderNameAr : commitResult.ProviderNameEn;

        var localizedClinicMessage = isArabic
            ? $"مرحباً، قمت بحجز موعد ({commitResult.ReferenceCode}) لخدمة {serviceName} مع {providerName} بتاريخ {startLocal}."
            : $"Hello, I booked an appointment ({commitResult.ReferenceCode}) for {serviceName} with {providerName} on {startLocal}.";

        var digits = PhoneNormalizer.ToWhatsAppDigits(settings.WhatsAppNumber);
        return $"https://wa.me/{digits}?text={Uri.EscapeDataString(localizedClinicMessage)}";
    }
}
