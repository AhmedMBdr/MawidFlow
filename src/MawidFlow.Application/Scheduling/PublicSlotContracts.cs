namespace MawidFlow.Application.Scheduling;

/// <summary>
/// A single available booking slot returned by the public slots endpoint.
/// </summary>
public sealed record PublicSlotItem(DateTime StartUtc, DateTime EndUtc);

/// <summary>
/// Response payload for <c>GET /api/public/slots</c>.
/// </summary>
public sealed record PublicSlotsResponse(
    string Date,
    string TimeZoneId,
    IReadOnlyList<PublicSlotItem> Slots);

/// <summary>
/// Application service for querying available public booking slots (<c>FR-003</c>–<c>FR-009</c>).
/// </summary>
public interface IPublicSlotService
{
    Task<PublicSlotsResponse> GetPublicSlotsAsync(
        Guid serviceId,
        Guid providerId,
        string date,
        CancellationToken ct = default);
}
