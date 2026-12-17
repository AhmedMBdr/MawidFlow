using System.Data;
using MawidFlow.Application.Identity;
using MawidFlow.Domain.Entities;
using MawidFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace MawidFlow.Infrastructure.Identity;

public sealed class EfRefreshTokenStore(
    AppDbContext db,
    ILogger<EfRefreshTokenStore> logger) : IRefreshTokenStore
{
    public Task<RefreshToken?> FindByHashAsync(string tokenHash, CancellationToken ct) =>
        db.RefreshTokens
            .AsNoTracking()
            .SingleOrDefaultAsync(t => t.TokenHash == tokenHash, ct);

    public async Task AddAsync(RefreshToken token, CancellationToken ct)
    {
        db.RefreshTokens.Add(token);
        await db.SaveChangesAsync(ct);
    }

    public async Task<bool> TryRotateAsync(
        Guid currentTokenId,
        RefreshToken replacement,
        DateTime nowUtc,
        CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);

        db.RefreshTokens.Add(replacement);
        await db.SaveChangesAsync(ct);

        var updated = await db.RefreshTokens
            .Where(t => t.Id == currentTokenId && t.RevokedAtUtc == null)
            .ExecuteUpdateAsync(s => s
                .SetProperty(t => t.RevokedAtUtc, t => t.CreatedAtUtc > nowUtc ? t.CreatedAtUtc : nowUtc)
                .SetProperty(t => t.ReplacedByTokenId, replacement.Id), ct);

        if (updated == 0)
        {
            await tx.RollbackAsync(ct);
            return false;
        }

        await tx.CommitAsync(ct);
        return true;
    }

    public async Task RevokeAsync(Guid tokenId, DateTime nowUtc, CancellationToken ct)
    {
        await db.RefreshTokens
            .Where(t => t.Id == tokenId && t.RevokedAtUtc == null)
            .ExecuteUpdateAsync(
                s => s.SetProperty(t => t.RevokedAtUtc, t => t.CreatedAtUtc > nowUtc ? t.CreatedAtUtc : nowUtc),
                ct);
    }

    public async Task RevokeFamilyAsync(Guid userId, Guid familyId, DateTime nowUtc, CancellationToken ct)
    {
        await db.RefreshTokens
            .Where(t => t.UserId == userId && t.FamilyId == familyId && t.RevokedAtUtc == null)
            .ExecuteUpdateAsync(
                s => s.SetProperty(t => t.RevokedAtUtc, t => t.CreatedAtUtc > nowUtc ? t.CreatedAtUtc : nowUtc),
                ct);

        logger.LogWarning("Refresh token family {FamilyId} revoked for user {UserId}", familyId, userId);
    }
}
