using MawidFlow.Application.Identity;
using MawidFlow.Domain.Entities;
using MawidFlow.Infrastructure.Identity;
using MawidFlow.Infrastructure.Persistence;
using MawidFlow.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MawidFlow.IntegrationTests.Identity;

[Trait("Category", "AuthAndSecurity")]
public sealed class IdentityStaffAccountServiceTests(PostgresTestFixture fixture)
    : IClassFixture<PostgresTestFixture>
{
    private static readonly DateTime FixedNow = new(2026, 12, 17, 10, 0, 0, DateTimeKind.Utc);
    private const string ValidPassword = "StrongPassword123!";

    [Fact]
    public async Task VerifyPassword_Correct_ReturnsAccountWithSingleRole()
    {
        await using var factory = new MawidFlowWebApplicationFactory(fixture.ConnectionString);
        var email = $"staff-{Guid.NewGuid():N}@mawidflow.test";
        var userId = await SeedUserAsync(factory, email, StaffRoles.Receptionist);

        await using var scope = factory.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<IStaffAccountService>();

        var account = await service.VerifyPasswordAsync(email, ValidPassword, CancellationToken.None);

        Assert.NotNull(account);
        Assert.Equal(userId, account.UserId);
        Assert.Equal("Test Staff", account.FullName);
        Assert.Equal(StaffRoles.Receptionist, account.Role);
        Assert.True(account.IsActive);
    }

    [Fact]
    public async Task VerifyPassword_Wrong_ReturnsNull_AndIncrementsAccessFailedCount()
    {
        await using var factory = new MawidFlowWebApplicationFactory(fixture.ConnectionString);
        var email = $"staff-{Guid.NewGuid():N}@mawidflow.test";
        var userId = await SeedUserAsync(factory, email, StaffRoles.Admin);

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<IStaffAccountService>();
            var result = await service.VerifyPasswordAsync(email, "WrongPassword!", CancellationToken.None);
            Assert.Null(result);
        }

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = await userManager.FindByIdAsync(userId.ToString());
            Assert.NotNull(user);
            Assert.Equal(1, user.AccessFailedCount);
        }
    }

    [Fact]
    public async Task VerifyPassword_FifthFailure_LocksOut_ThenCorrectPasswordReturnsNull()
    {
        await using var factory = new MawidFlowWebApplicationFactory(fixture.ConnectionString);
        var email = $"staff-{Guid.NewGuid():N}@mawidflow.test";
        var userId = await SeedUserAsync(factory, email, StaffRoles.Admin);

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<IStaffAccountService>();
            for (var i = 0; i < 5; i++)
            {
                var attempt = await service.VerifyPasswordAsync(email, "WrongPassword!", CancellationToken.None);
                Assert.Null(attempt);
            }

            var lockedAttempt = await service.VerifyPasswordAsync(email, ValidPassword, CancellationToken.None);
            Assert.Null(lockedAttempt);
        }

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = await userManager.FindByIdAsync(userId.ToString());
            Assert.NotNull(user);
            Assert.NotNull(user.LockoutEnd);
            Assert.True(user.LockoutEnd > DateTimeOffset.UtcNow);
        }
    }

    [Fact]
    public async Task VerifyPassword_UnknownEmail_ReturnsNull()
    {
        await using var factory = new MawidFlowWebApplicationFactory(fixture.ConnectionString);
        await using var scope = factory.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<IStaffAccountService>();

        var result = await service.VerifyPasswordAsync(
            $"missing-{Guid.NewGuid():N}@mawidflow.test",
            ValidPassword,
            CancellationToken.None);

        Assert.Null(result);
    }

    [Fact]
    public async Task VerifyPassword_UserWithTwoRoles_ReturnsNullRole()
    {
        await using var factory = new MawidFlowWebApplicationFactory(fixture.ConnectionString);
        var email = $"staff-{Guid.NewGuid():N}@mawidflow.test";
        var userId = await SeedUserAsync(factory, email, StaffRoles.Admin, StaffRoles.Receptionist);

        await using var scope = factory.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<IStaffAccountService>();

        var account = await service.VerifyPasswordAsync(email, ValidPassword, CancellationToken.None);

        Assert.NotNull(account);
        Assert.Equal(userId, account.UserId);
        Assert.Null(account.Role);
    }

    [Fact]
    public async Task FindActiveProviderId_LinkedActive_ReturnsId_InactiveOrUnlinked_ReturnsNull()
    {
        await using var factory = new MawidFlowWebApplicationFactory(fixture.ConnectionString);
        var activeEmail = $"prov-active-{Guid.NewGuid():N}@mawidflow.test";
        var inactiveEmail = $"prov-inactive-{Guid.NewGuid():N}@mawidflow.test";
        var unlinkedEmail = $"prov-unlinked-{Guid.NewGuid():N}@mawidflow.test";

        var activeUserId = await SeedUserAsync(factory, activeEmail, StaffRoles.Provider);
        var inactiveUserId = await SeedUserAsync(factory, inactiveEmail, StaffRoles.Provider);
        var unlinkedUserId = await SeedUserAsync(factory, unlinkedEmail, StaffRoles.Provider);

        var activeProviderId = Guid.CreateVersion7();
        var inactiveProviderId = Guid.CreateVersion7();

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Providers.AddRange(
                new Provider
                {
                    Id = activeProviderId,
                    UserId = activeUserId,
                    NameAr = "د. نشط",
                    NameEn = "Dr. Active",
                    IsActive = true,
                    CreatedAtUtc = FixedNow
                },
                new Provider
                {
                    Id = inactiveProviderId,
                    UserId = inactiveUserId,
                    NameAr = "د. غير نشط",
                    NameEn = "Dr. Inactive",
                    IsActive = false,
                    CreatedAtUtc = FixedNow
                });
            await db.SaveChangesAsync();
        }

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<IStaffAccountService>();

            Assert.Equal(activeProviderId, await service.FindActiveProviderIdAsync(activeUserId, CancellationToken.None));
            Assert.Null(await service.FindActiveProviderIdAsync(inactiveUserId, CancellationToken.None));
            Assert.Null(await service.FindActiveProviderIdAsync(unlinkedUserId, CancellationToken.None));
        }
    }

    private static async Task<Guid> SeedUserAsync(
        MawidFlowWebApplicationFactory factory,
        string email,
        params string[] roles)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        var user = new ApplicationUser
        {
            Id = Guid.CreateVersion7(),
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            FullName = "Test Staff",
            IsActive = true,
            CreatedAtUtc = FixedNow
        };

        var createResult = await userManager.CreateAsync(user, ValidPassword);
        Assert.True(createResult.Succeeded, string.Join(",", createResult.Errors.Select(e => e.Code)));

        foreach (var role in roles)
        {
            var roleResult = await userManager.AddToRoleAsync(user, role);
            Assert.True(roleResult.Succeeded, string.Join(",", roleResult.Errors.Select(e => e.Code)));
        }

        return user.Id;
    }
}
