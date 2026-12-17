using MawidFlow.Application.Catalog;
using MawidFlow.Domain.Common;
using MawidFlow.Domain.Entities;
using MawidFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MawidFlow.Infrastructure.Catalog;

/// <summary>
/// EF Core persistence store for catalog <see cref="Service"/> entities.
/// </summary>
public sealed class EfServiceStore(
    AppDbContext db,
    TimeProvider timeProvider) : IServiceStore
{
    public async Task<IReadOnlyList<PublicServiceResponse>> GetPublicAsync(CancellationToken ct = default) =>
        await db.Services
            .AsNoTracking()
            .Where(s =>
                s.IsActive
                && db.ProviderServices.Any(ps =>
                    ps.ServiceId == s.Id
                    && db.Providers.Any(p => p.Id == ps.ProviderId && p.IsActive)))
            .OrderBy(s => s.DisplayOrder)
            .ThenBy(s => s.NameEn)
            .Select(s => new PublicServiceResponse(
                s.Id,
                s.NameAr,
                s.NameEn,
                s.DescriptionAr,
                s.DescriptionEn,
                s.DurationMinutes,
                s.Price))
            .ToListAsync(ct);

    public async Task<IReadOnlyList<AdminServiceResponse>> GetAllAsync(CancellationToken ct = default)
    {
        var items = await db.Services
            .AsNoTracking()
            .OrderBy(s => s.DisplayOrder)
            .ThenBy(s => s.NameEn)
            .Select(s => new AdminServiceResponse(
                s.Id,
                s.NameAr,
                s.NameEn,
                s.DescriptionAr,
                s.DescriptionEn,
                s.DurationMinutes,
                s.BufferMinutes,
                s.Price,
                s.IsActive,
                s.DisplayOrder,
                s.CreatedAtUtc))
            .ToListAsync(ct);

        for (var i = 0; i < items.Count; i++)
        {
            if (items[i].CreatedAtUtc.Kind != DateTimeKind.Utc)
            {
                items[i] = items[i] with { CreatedAtUtc = EnsureUtc(items[i].CreatedAtUtc) };
            }
        }

        return items;
    }

    public async Task<AdminServiceResponse> CreateAsync(
        CreateServiceRequest request,
        CancellationToken ct = default)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        // PostgreSQL timestamptz stores microsecond precision (10 ticks = 1 us).
        var createdAtUtc = new DateTime(now.Ticks - (now.Ticks % 10), DateTimeKind.Utc);

        var entity = new Service
        {
            Id = EntityId.New(),
            NameAr = request.NameAr.Trim(),
            NameEn = request.NameEn.Trim(),
            DescriptionAr = NormalizeOptionalText(request.DescriptionAr),
            DescriptionEn = NormalizeOptionalText(request.DescriptionEn),
            DurationMinutes = request.DurationMinutes,
            BufferMinutes = request.BufferMinutes,
            Price = request.Price,
            IsActive = request.IsActive,
            DisplayOrder = request.DisplayOrder,
            CreatedAtUtc = createdAtUtc
        };

        db.Services.Add(entity);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (PostgresExceptionTranslator.TryTranslate(ex, out var translated))
        {
            throw translated;
        }

        return ToAdminResponse(entity);
    }

    public async Task<AdminServiceResponse?> UpdateAsync(
        Guid id,
        UpdateServiceRequest request,
        CancellationToken ct = default)
    {
        var entity = await db.Services.SingleOrDefaultAsync(s => s.Id == id, ct);
        if (entity is null)
        {
            return null;
        }

        entity.NameAr = request.NameAr.Trim();
        entity.NameEn = request.NameEn.Trim();
        entity.DescriptionAr = NormalizeOptionalText(request.DescriptionAr);
        entity.DescriptionEn = NormalizeOptionalText(request.DescriptionEn);
        entity.DurationMinutes = request.DurationMinutes;
        entity.BufferMinutes = request.BufferMinutes;
        entity.Price = request.Price;
        entity.IsActive = request.IsActive;
        entity.DisplayOrder = request.DisplayOrder;

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (PostgresExceptionTranslator.TryTranslate(ex, out var translated))
        {
            throw translated;
        }

        return ToAdminResponse(entity);
    }

    private static string? NormalizeOptionalText(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static AdminServiceResponse ToAdminResponse(Service entity) =>
        new(
            entity.Id,
            entity.NameAr,
            entity.NameEn,
            entity.DescriptionAr,
            entity.DescriptionEn,
            entity.DurationMinutes,
            entity.BufferMinutes,
            entity.Price,
            entity.IsActive,
            entity.DisplayOrder,
            EnsureUtc(entity.CreatedAtUtc));

    private static DateTime EnsureUtc(DateTime value) =>
        value.Kind == DateTimeKind.Utc
            ? value
            : DateTime.SpecifyKind(value, DateTimeKind.Utc);
}
