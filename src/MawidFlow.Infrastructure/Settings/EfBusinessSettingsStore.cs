using MawidFlow.Application.Settings;
using MawidFlow.Domain.Common;
using MawidFlow.Domain.Entities;
using MawidFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MawidFlow.Infrastructure.Settings;

/// <summary>
/// EF Core persistence store for the singleton <see cref="BusinessSettings"/> row (<c>Id = 1</c>).
/// </summary>
public sealed class EfBusinessSettingsStore(
    AppDbContext db,
    TimeProvider timeProvider) : IBusinessSettingsStore
{
    private const int SingletonId = 1;

    public async Task<BusinessSettingsSnapshot> GetAsync(CancellationToken ct = default)
    {
        var snapshot = await db.BusinessSettings
            .AsNoTracking()
            .Where(x => x.Id == SingletonId)
            .Select(x => new BusinessSettingsSnapshot(
                x.NameAr,
                x.NameEn,
                x.LogoUrl,
                x.PrimaryColor,
                x.TimeZoneId,
                x.DefaultLocale,
                x.Currency,
                x.WhatsAppNumber,
                x.CancellationCutoffHours,
                x.TerminologyPreset,
                x.RowVersion,
                x.UpdatedAtUtc))
            .SingleAsync(ct);

        return snapshot with { UpdatedAtUtc = EnsureUtc(snapshot.UpdatedAtUtc) };
    }

    public async Task<BusinessSettingsSnapshot> UpdateAsync(
        UpdateBusinessSettingsRequest request,
        CancellationToken ct = default)
    {
        var entity = await db.BusinessSettings.SingleAsync(x => x.Id == SingletonId, ct);

        // Enforce stale rowVersion even when submitted field values are identical to current DB state.
        if (entity.RowVersion != request.RowVersion)
        {
            throw new ConcurrencyConflictException();
        }

        db.Entry(entity).Property(x => x.RowVersion).OriginalValue = request.RowVersion;

        entity.NameAr = request.NameAr.Trim();
        entity.NameEn = request.NameEn.Trim();
        entity.LogoUrl = string.IsNullOrWhiteSpace(request.LogoUrl) ? null : request.LogoUrl.Trim();
        entity.PrimaryColor = request.PrimaryColor.Trim().ToUpperInvariant();
        entity.TimeZoneId = request.TimeZoneId.Trim();
        entity.DefaultLocale = request.DefaultLocale;
        entity.Currency = request.Currency;
        entity.WhatsAppNumber = request.WhatsAppNumber;
        entity.CancellationCutoffHours = request.CancellationCutoffHours;
        entity.TerminologyPreset = request.TerminologyPreset;
        entity.UpdatedAtUtc = timeProvider.GetUtcNow().UtcDateTime;

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (PostgresExceptionTranslator.TryTranslate(ex, out var translated))
        {
            throw translated;
        }

        return ToSnapshot(entity);
    }

    private static BusinessSettingsSnapshot ToSnapshot(BusinessSettings entity) =>
        new(
            entity.NameAr,
            entity.NameEn,
            entity.LogoUrl,
            entity.PrimaryColor,
            entity.TimeZoneId,
            entity.DefaultLocale,
            entity.Currency,
            entity.WhatsAppNumber,
            entity.CancellationCutoffHours,
            entity.TerminologyPreset,
            entity.RowVersion,
            EnsureUtc(entity.UpdatedAtUtc));

    private static DateTime EnsureUtc(DateTime value) =>
        value.Kind == DateTimeKind.Utc
            ? value
            : DateTime.SpecifyKind(value, DateTimeKind.Utc);
}
