using MawidFlow.Application.Common.Ports;
using MawidFlow.Application.Scheduling;
using MawidFlow.Application.Settings;
using MawidFlow.Domain.Common;

namespace MawidFlow.Application.Catalog;

/// <summary>
/// Coordinates business-local-to-UTC conversion, DST gap validation, and persistence for blocked time slots (FR-022).
/// </summary>
public sealed class BlockedSlotService(
    IBlockedSlotStore store,
    IBusinessSettingsService settingsService,
    ITimeZoneValidator timeZoneValidator) : IBlockedSlotService
{
    public Task<IReadOnlyList<BlockedSlotResponse>> ListAsync(
        DateTime fromUtc,
        DateTime toUtc,
        Guid? providerId,
        CancellationToken ct = default)
    {
        var normalizedFrom = NormalizeUtc(fromUtc);
        var normalizedTo = NormalizeUtc(toUtc);

        if (normalizedTo <= normalizedFrom)
        {
            throw new DomainException(DomainErrors.ValidationFailed(
                new Dictionary<string, string[]> { ["toUtc"] = ["END_BEFORE_START"] }));
        }

        return store.ListAsync(normalizedFrom, normalizedTo, providerId, ct);
    }

    public async Task<BlockedSlotResponse> CreateAsync(
        CreateBlockedSlotRequest request,
        CancellationToken ct = default)
    {
        if (!BlockedSlotValidator.TryParseLocalDateTime(request.StartLocal, out var startLocal))
        {
            throw new DomainException(DomainErrors.ValidationFailed(
                new Dictionary<string, string[]> { ["startLocal"] = ["DATETIME_LOCAL_INVALID"] }));
        }

        if (!BlockedSlotValidator.TryParseLocalDateTime(request.EndLocal, out var endLocal))
        {
            throw new DomainException(DomainErrors.ValidationFailed(
                new Dictionary<string, string[]> { ["endLocal"] = ["DATETIME_LOCAL_INVALID"] }));
        }

        var settings = await settingsService.GetCurrentAsync(ct);
        var businessTimeZone = timeZoneValidator.ResolveOrThrow(settings.TimeZoneId);

        var startUtc = BusinessTimeConverter.ConvertLocalToUtc(
            DateOnly.FromDateTime(startLocal),
            TimeOnly.FromDateTime(startLocal),
            businessTimeZone);

        var endUtc = BusinessTimeConverter.ConvertLocalToUtc(
            DateOnly.FromDateTime(endLocal),
            TimeOnly.FromDateTime(endLocal),
            businessTimeZone);

        if (endUtc <= startUtc)
        {
            throw new DomainException(DomainErrors.ValidationFailed(
                new Dictionary<string, string[]> { ["endLocal"] = ["END_BEFORE_START"] }));
        }

        var normalizedReason = string.IsNullOrWhiteSpace(request.Reason)
            ? null
            : request.Reason.Trim();

        return await store.CreateAsync(request.ProviderId, startUtc, endUtc, normalizedReason, ct);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var deleted = await store.DeleteAsync(id, ct);
        if (!deleted)
        {
            throw new DomainException(DomainErrors.NotFound());
        }
    }

    private static DateTime NormalizeUtc(DateTime value) =>
        value.Kind switch
        {
            DateTimeKind.Utc => value,
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
        };
}
