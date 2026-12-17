namespace MawidFlow.Domain.Common;

public sealed record SlotAlternative(
    Guid ProviderId,
    string ProviderNameAr,
    string ProviderNameEn,
    DateTime StartUtc,
    DateTime EndUtc);
