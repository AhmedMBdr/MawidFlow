using MawidFlow.Domain.Entities;
using MawidFlow.Infrastructure.Identity;
using MawidFlow.Infrastructure.Persistence;
using MawidFlow.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace MawidFlow.IntegrationTests.Identity;

[Trait("Category", "AuthAndSecurity")]
public sealed class RefreshTokenStoreTests(PostgresTestFixture fixture)
    : IClassFixture<PostgresTestFixture>
{
    private static readonly DateTime FixedNow = new(2026, 12, 17, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task AddAsync_ThenFindByHash_ReturnsToken()
    {
        var userId = await SeedUserAsync();
        var hash = new string('a', 64);
        var token = CreateToken(userId, Guid.CreateVersion7(), hash);

        await using (var db = fixture.CreateDbContext())
        {
            var store = new EfRefreshTokenStore(db, NullLogger<EfRefreshTokenStore>.Instance);
            await store.AddAsync(token, CancellationToken.None);
        }

        await using (var db = fixture.CreateDbContext())
        {
            var store = new EfRefreshTokenStore(db, NullLogger<EfRefreshTokenStore>.Instance);
            var found = await store.FindByHashAsync(hash, CancellationToken.None);

            Assert.NotNull(found);
            Assert.Equal(token.Id, found.Id);
            Assert.Equal(userId, found.UserId);
            Assert.Equal(hash, found.TokenHash);
            Assert.Equal(token.FamilyId, found.FamilyId);
            Assert.Null(found.RevokedAtUtc);
        }
    }

    [Fact]
    public async Task TryRotate_Unrevoked_RevokesCurrentAndLinksReplacement()
    {
        var userId = await SeedUserAsync();
        var familyId = Guid.CreateVersion7();
        var current = CreateToken(userId, familyId, new string('b', 64));
        var replacement = CreateToken(userId, familyId, new string('c', 64));
        var rotateAt = FixedNow.AddMinutes(5);

        await using (var db = fixture.CreateDbContext())
        {
            var store = new EfRefreshTokenStore(db, NullLogger<EfRefreshTokenStore>.Instance);
            await store.AddAsync(current, CancellationToken.None);
        }

        bool rotated;
        await using (var db = fixture.CreateDbContext())
        {
            var store = new EfRefreshTokenStore(db, NullLogger<EfRefreshTokenStore>.Instance);
            rotated = await store.TryRotateAsync(current.Id, replacement, rotateAt, CancellationToken.None);
        }

        Assert.True(rotated);

        await using (var db = fixture.CreateDbContext())
        {
            var persistedCurrent = await db.RefreshTokens.AsNoTracking().SingleAsync(t => t.Id == current.Id);
            var persistedReplacement = await db.RefreshTokens.AsNoTracking().SingleAsync(t => t.Id == replacement.Id);

            Assert.Equal(rotateAt, persistedCurrent.RevokedAtUtc);
            Assert.Equal(replacement.Id, persistedCurrent.ReplacedByTokenId);
            Assert.Null(persistedReplacement.RevokedAtUtc);
            Assert.Equal(familyId, persistedReplacement.FamilyId);
        }
    }

    [Fact]
    public async Task TryRotate_AlreadyRevoked_ReturnsFalse_AndPersistsNoReplacement()
    {
        var userId = await SeedUserAsync();
        var familyId = Guid.CreateVersion7();
        var current = CreateToken(userId, familyId, new string('d', 64));
        current.RevokedAtUtc = FixedNow.AddMinutes(1);
        var replacement = CreateToken(userId, familyId, new string('e', 64));

        await using (var db = fixture.CreateDbContext())
        {
            var store = new EfRefreshTokenStore(db, NullLogger<EfRefreshTokenStore>.Instance);
            await store.AddAsync(current, CancellationToken.None);
        }

        bool rotated;
        await using (var db = fixture.CreateDbContext())
        {
            var store = new EfRefreshTokenStore(db, NullLogger<EfRefreshTokenStore>.Instance);
            rotated = await store.TryRotateAsync(current.Id, replacement, FixedNow.AddMinutes(5), CancellationToken.None);
        }

        Assert.False(rotated);

        await using (var db = fixture.CreateDbContext())
        {
            var replacementExists = await db.RefreshTokens.AnyAsync(t => t.Id == replacement.Id);
            Assert.False(replacementExists);
        }
    }

    [Fact]
    public async Task TryRotate_Concurrent_ExactlyOneWins()
    {
        var userId = await SeedUserAsync();
        var familyId = Guid.CreateVersion7();
        var current = CreateToken(userId, familyId, new string('f', 64));
        var replacement1 = CreateToken(userId, familyId, new string('1', 64));
        var replacement2 = CreateToken(userId, familyId, new string('2', 64));
        var rotateAt = FixedNow.AddMinutes(5);

        await using (var db = fixture.CreateDbContext())
        {
            var store = new EfRefreshTokenStore(db, NullLogger<EfRefreshTokenStore>.Instance);
            await store.AddAsync(current, CancellationToken.None);
        }

        await using var db1 = fixture.CreateDbContext();
        await using var db2 = fixture.CreateDbContext();
        var store1 = new EfRefreshTokenStore(db1, NullLogger<EfRefreshTokenStore>.Instance);
        var store2 = new EfRefreshTokenStore(db2, NullLogger<EfRefreshTokenStore>.Instance);

        var results = await Task.WhenAll(
            store1.TryRotateAsync(current.Id, replacement1, rotateAt, CancellationToken.None),
            store2.TryRotateAsync(current.Id, replacement2, rotateAt, CancellationToken.None));

        Assert.Single(results, r => r);
        Assert.Single(results, r => !r);

        await using var verifyDb = fixture.CreateDbContext();
        var familyTokens = await verifyDb.RefreshTokens
            .AsNoTracking()
            .Where(t => t.FamilyId == familyId)
            .ToListAsync();

        Assert.Equal(2, familyTokens.Count);
        Assert.Single(familyTokens, t => t.Id != current.Id && t.RevokedAtUtc is null);
    }

    [Fact]
    public async Task RevokeFamily_RevokesOnlyActiveRowsOfThatUserFamily()
    {
        var userId = await SeedUserAsync();
        var targetFamily = Guid.CreateVersion7();
        var otherFamily = Guid.CreateVersion7();
        var earlierRevokedAt = FixedNow.AddMinutes(2);
        var revokeFamilyAt = FixedNow.AddMinutes(10);

        var activeInFamily = CreateToken(userId, targetFamily, new string('3', 64));
        var alreadyRevokedInFamily = CreateToken(userId, targetFamily, new string('4', 64));
        alreadyRevokedInFamily.RevokedAtUtc = earlierRevokedAt;
        var activeInOtherFamily = CreateToken(userId, otherFamily, new string('5', 64));

        await using (var db = fixture.CreateDbContext())
        {
            var store = new EfRefreshTokenStore(db, NullLogger<EfRefreshTokenStore>.Instance);
            await store.AddAsync(activeInFamily, CancellationToken.None);
            await store.AddAsync(alreadyRevokedInFamily, CancellationToken.None);
            await store.AddAsync(activeInOtherFamily, CancellationToken.None);
        }

        await using (var db = fixture.CreateDbContext())
        {
            var store = new EfRefreshTokenStore(db, NullLogger<EfRefreshTokenStore>.Instance);
            await store.RevokeFamilyAsync(userId, targetFamily, revokeFamilyAt, CancellationToken.None);
        }

        await using (var db = fixture.CreateDbContext())
        {
            var t1 = await db.RefreshTokens.AsNoTracking().SingleAsync(t => t.Id == activeInFamily.Id);
            var t2 = await db.RefreshTokens.AsNoTracking().SingleAsync(t => t.Id == alreadyRevokedInFamily.Id);
            var t3 = await db.RefreshTokens.AsNoTracking().SingleAsync(t => t.Id == activeInOtherFamily.Id);

            Assert.Equal(revokeFamilyAt, t1.RevokedAtUtc);
            Assert.Equal(earlierRevokedAt, t2.RevokedAtUtc);
            Assert.Null(t3.RevokedAtUtc);
        }
    }

    [Fact]
    public async Task Revoke_RevokesSingleToken()
    {
        var userId = await SeedUserAsync();
        var familyId = Guid.CreateVersion7();
        var token1 = CreateToken(userId, familyId, new string('6', 64));
        var token2 = CreateToken(userId, familyId, new string('7', 64));
        var revokeAt = FixedNow.AddMinutes(3);

        await using (var db = fixture.CreateDbContext())
        {
            var store = new EfRefreshTokenStore(db, NullLogger<EfRefreshTokenStore>.Instance);
            await store.AddAsync(token1, CancellationToken.None);
            await store.AddAsync(token2, CancellationToken.None);
        }

        await using (var db = fixture.CreateDbContext())
        {
            var store = new EfRefreshTokenStore(db, NullLogger<EfRefreshTokenStore>.Instance);
            await store.RevokeAsync(token1.Id, revokeAt, CancellationToken.None);
        }

        await using (var db = fixture.CreateDbContext())
        {
            var persisted1 = await db.RefreshTokens.AsNoTracking().SingleAsync(t => t.Id == token1.Id);
            var persisted2 = await db.RefreshTokens.AsNoTracking().SingleAsync(t => t.Id == token2.Id);

            Assert.Equal(revokeAt, persisted1.RevokedAtUtc);
            Assert.Null(persisted2.RevokedAtUtc);
        }
    }

    [Fact]
    public async Task RevokeFamily_WhenNowPrecedesCreatedAt_ClampsRevokedAtToCreatedAt()
    {
        var userId = await SeedUserAsync();
        var familyId = Guid.CreateVersion7();
        var token = CreateToken(userId, familyId, new string('8', 64));
        var earlierNow = token.CreatedAtUtc.AddSeconds(-5);

        await using (var db = fixture.CreateDbContext())
        {
            var store = new EfRefreshTokenStore(db, NullLogger<EfRefreshTokenStore>.Instance);
            await store.AddAsync(token, CancellationToken.None);
        }

        await using (var db = fixture.CreateDbContext())
        {
            var store = new EfRefreshTokenStore(db, NullLogger<EfRefreshTokenStore>.Instance);
            await store.RevokeFamilyAsync(userId, familyId, earlierNow, CancellationToken.None);
        }

        await using (var db = fixture.CreateDbContext())
        {
            var persisted = await db.RefreshTokens.AsNoTracking().SingleAsync(t => t.Id == token.Id);
            Assert.Equal(token.CreatedAtUtc, persisted.RevokedAtUtc);
        }
    }

    private async Task<Guid> SeedUserAsync()
    {
        var userId = Guid.CreateVersion7();
        var email = $"user-{userId:N}@mawidflow.test";

        await using var db = fixture.CreateDbContext();
        db.Users.Add(new ApplicationUser
        {
            Id = userId,
            UserName = email,
            NormalizedUserName = email.ToUpperInvariant(),
            Email = email,
            NormalizedEmail = email.ToUpperInvariant(),
            FullName = "Test User",
            IsActive = true,
            CreatedAtUtc = FixedNow
        });
        await db.SaveChangesAsync();
        return userId;
    }

    private static RefreshToken CreateToken(Guid userId, Guid familyId, string tokenHash) => new()
    {
        Id = Guid.CreateVersion7(),
        UserId = userId,
        TokenHash = tokenHash,
        FamilyId = familyId,
        CreatedAtUtc = FixedNow,
        ExpiresAtUtc = FixedNow.AddDays(7),
        CreatedByIp = "127.0.0.1"
    };
}
