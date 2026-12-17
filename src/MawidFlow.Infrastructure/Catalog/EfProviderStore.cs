using MawidFlow.Application.Catalog;
using MawidFlow.Application.Identity;
using MawidFlow.Domain.Common;
using MawidFlow.Domain.Entities;
using MawidFlow.Domain.Enums;
using MawidFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MawidFlow.Infrastructure.Catalog;

/// <summary>
/// EF Core persistence store for catalog <see cref="Provider"/> entities and <see cref="ProviderService"/> links.
/// </summary>
public sealed class EfProviderStore(
    AppDbContext db,
    TimeProvider timeProvider) : IProviderStore
{
    public async Task<IReadOnlyList<PublicProviderResponse>?> GetPublicByServiceAsync(
        Guid serviceId,
        CancellationToken ct = default)
    {
        var serviceIsActive = await db.Services
            .AsNoTracking()
            .AnyAsync(s => s.Id == serviceId && s.IsActive, ct);

        if (!serviceIsActive)
        {
            return null;
        }

        return await db.Providers
            .AsNoTracking()
            .Join(
                db.ProviderServices.AsNoTracking().Where(ps => ps.ServiceId == serviceId),
                p => p.Id,
                ps => ps.ProviderId,
                (p, _) => p)
            .Where(p => p.IsActive)
            .OrderBy(p => p.DisplayOrder)
            .ThenBy(p => p.NameEn)
            .Select(p => new PublicProviderResponse(
                p.Id,
                p.NameAr,
                p.NameEn,
                p.SpecialtyAr,
                p.SpecialtyEn))
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<AdminProviderResponse>> GetAllAdminAsync(CancellationToken ct = default)
    {
        var providers = await db.Providers
            .AsNoTracking()
            .OrderBy(p => p.DisplayOrder)
            .ThenBy(p => p.NameEn)
            .ToListAsync(ct);

        var links = await db.ProviderServices
            .AsNoTracking()
            .Select(ps => new { ps.ProviderId, ps.ServiceId })
            .ToListAsync(ct);

        var serviceIdsByProvider = links
            .GroupBy(l => l.ProviderId)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyList<Guid>)g.Select(x => x.ServiceId).OrderBy(id => id).ToArray());

        var result = new List<AdminProviderResponse>(providers.Count);
        foreach (var provider in providers)
        {
            var serviceIds = serviceIdsByProvider.TryGetValue(provider.Id, out var ids)
                ? ids
                : Array.Empty<Guid>();

            result.Add(ToAdminResponse(provider, serviceIds));
        }

        return result;
    }

    public async Task<AdminProviderResponse> CreateAsync(
        CreateProviderRequest request,
        CancellationToken ct = default)
    {
        if (request.UserId.HasValue)
        {
            await ValidateUserLinkAsync(request.UserId.Value, excludeProviderId: null, ct);
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        // PostgreSQL timestamptz stores microsecond precision (10 ticks = 1 us).
        var createdAtUtc = new DateTime(now.Ticks - (now.Ticks % 10), DateTimeKind.Utc);

        var entity = new Provider
        {
            Id = EntityId.New(),
            UserId = request.UserId,
            NameAr = request.NameAr.Trim(),
            NameEn = request.NameEn.Trim(),
            SpecialtyAr = NormalizeOptionalText(request.SpecialtyAr),
            SpecialtyEn = NormalizeOptionalText(request.SpecialtyEn),
            IsActive = request.IsActive,
            DisplayOrder = request.DisplayOrder,
            CreatedAtUtc = createdAtUtc
        };

        db.Providers.Add(entity);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (PostgresExceptionTranslator.TryTranslate(ex, out var translated))
        {
            throw translated;
        }

        return ToAdminResponse(entity, Array.Empty<Guid>());
    }

    public async Task<AdminProviderResponse?> UpdateAsync(
        Guid id,
        UpdateProviderRequest request,
        CancellationToken ct = default)
    {
        var entity = await db.Providers.SingleOrDefaultAsync(p => p.Id == id, ct);
        if (entity is null)
        {
            return null;
        }

        if (request.UserId.HasValue)
        {
            await ValidateUserLinkAsync(request.UserId.Value, excludeProviderId: id, ct);
        }

        if (!request.IsActive)
        {
            var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
            var conflicts = await db.Appointments
                .AsNoTracking()
                .Where(a =>
                    a.ProviderId == id
                    && (a.Status == AppointmentStatus.Pending
                        || a.Status == AppointmentStatus.Confirmed
                        || a.Status == AppointmentStatus.CheckedIn)
                    && a.EndUtc > nowUtc)
                .OrderBy(a => a.StartUtc)
                .Select(a => new AppointmentConflict(a.Id, a.ReferenceCode, a.StartUtc))
                .ToListAsync(ct);

            if (conflicts.Count > 0)
            {
                for (var i = 0; i < conflicts.Count; i++)
                {
                    if (conflicts[i].StartUtc.Kind != DateTimeKind.Utc)
                    {
                        conflicts[i] = conflicts[i] with { StartUtc = EnsureUtc(conflicts[i].StartUtc) };
                    }
                }

                throw new DomainException(DomainErrors.ProviderHasFutureAppointments(conflicts));
            }
        }

        entity.UserId = request.UserId;
        entity.NameAr = request.NameAr.Trim();
        entity.NameEn = request.NameEn.Trim();
        entity.SpecialtyAr = NormalizeOptionalText(request.SpecialtyAr);
        entity.SpecialtyEn = NormalizeOptionalText(request.SpecialtyEn);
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

        var serviceIds = await db.ProviderServices
            .AsNoTracking()
            .Where(ps => ps.ProviderId == id)
            .Select(ps => ps.ServiceId)
            .OrderBy(sid => sid)
            .ToArrayAsync(ct);

        return ToAdminResponse(entity, serviceIds);
    }

    public async Task<AdminProviderResponse?> ReplaceServicesAsync(
        Guid providerId,
        IReadOnlyList<Guid> serviceIds,
        CancellationToken ct = default)
    {
        var provider = await db.Providers
            .AsNoTracking()
            .SingleOrDefaultAsync(p => p.Id == providerId, ct);

        if (provider is null)
        {
            return null;
        }

        var distinctIds = serviceIds
            .Distinct()
            .OrderBy(id => id)
            .ToArray();

        if (distinctIds.Length > 0)
        {
            var existingCount = await db.Services
                .AsNoTracking()
                .CountAsync(s => distinctIds.Contains(s.Id), ct);

            if (existingCount != distinctIds.Length)
            {
                throw new DomainException(DomainErrors.NotFound());
            }
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        await db.ProviderServices
            .Where(ps => ps.ProviderId == providerId)
            .ExecuteDeleteAsync(ct);

        if (distinctIds.Length > 0)
        {
            foreach (var serviceId in distinctIds)
            {
                db.ProviderServices.Add(new ProviderService
                {
                    ProviderId = providerId,
                    ServiceId = serviceId
                });
            }

            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (Exception ex) when (PostgresExceptionTranslator.TryTranslate(ex, out var translated))
            {
                throw translated;
            }
        }

        await transaction.CommitAsync(ct);

        return ToAdminResponse(provider, distinctIds);
    }

    private async Task ValidateUserLinkAsync(
        Guid userId,
        Guid? excludeProviderId,
        CancellationToken ct)
    {
        var userExists = await db.Users
            .AsNoTracking()
            .AnyAsync(u => u.Id == userId, ct);

        if (!userExists)
        {
            throw new DomainException(DomainErrors.NotFound());
        }

        var roleNames = await db.UserRoles
            .AsNoTracking()
            .Where(ur => ur.UserId == userId)
            .Join(
                db.Roles.AsNoTracking(),
                ur => ur.RoleId,
                r => r.Id,
                (_, r) => r.Name)
            .ToListAsync(ct);

        if (roleNames.Count != 1 || !string.Equals(roleNames[0], StaffRoles.Provider, StringComparison.Ordinal))
        {
            throw new DomainException(DomainErrors.ProviderRoleRequired());
        }

        var alreadyLinked = await db.Providers
            .AsNoTracking()
            .AnyAsync(
                p => p.UserId == userId && (!excludeProviderId.HasValue || p.Id != excludeProviderId.Value),
                ct);

        if (alreadyLinked)
        {
            throw new DuplicateResourceException("This user is already linked to another provider.");
        }
    }

    private static string? NormalizeOptionalText(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static AdminProviderResponse ToAdminResponse(Provider entity, IReadOnlyList<Guid> serviceIds) =>
        new(
            entity.Id,
            entity.UserId,
            entity.NameAr,
            entity.NameEn,
            entity.SpecialtyAr,
            entity.SpecialtyEn,
            entity.IsActive,
            entity.DisplayOrder,
            serviceIds,
            EnsureUtc(entity.CreatedAtUtc));

    private static DateTime EnsureUtc(DateTime value) =>
        value.Kind == DateTimeKind.Utc
            ? value
            : DateTime.SpecifyKind(value, DateTimeKind.Utc);
}
