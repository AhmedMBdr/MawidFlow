using MawidFlow.Application.Identity;
using MawidFlow.Infrastructure.Identity;
using MawidFlow.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MawidFlow.IntegrationTests.Identity;

[Trait("Category", "AuthAndSecurity")]
public sealed class NonDemoAdminBootstrapperTests : IAsyncLifetime
{
    private readonly PostgresTestFixture _fixture = new();

    public Task InitializeAsync() => _fixture.InitializeAsync();
    public Task DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task EmptyDb_DemoDisabled_CreatesSingleActiveAdmin()
    {
        const string adminEmail = "admin@mawidflow.test";
        const string adminPassword = "AdminPassword123!";

        await using var factory = new MawidFlowWebApplicationFactory(
            _fixture.ConnectionString,
            settings: new Dictionary<string, string?>
            {
                ["MawidFlow:Demo:Enabled"] = "false",
                ["Bootstrap:AdminEmail"] = adminEmail,
                ["Bootstrap:AdminPassword"] = adminPassword
            });

        using var _ = factory.CreateClient();

        await using var scope = factory.Services.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        var users = await userManager.Users.ToListAsync();
        var admin = Assert.Single(users);
        Assert.Equal(adminEmail, admin.Email);
        Assert.True(admin.IsActive);
        Assert.True(admin.EmailConfirmed);
        Assert.True(admin.LockoutEnabled);
        Assert.True(await userManager.IsInRoleAsync(admin, StaffRoles.Admin));
        Assert.True(await userManager.CheckPasswordAsync(admin, adminPassword));
    }

    [Fact]
    public async Task EmptyDb_DemoDisabled_MissingSettings_FailsFast()
    {
        await using var factory = new MawidFlowWebApplicationFactory(
            _fixture.ConnectionString,
            settings: new Dictionary<string, string?>
            {
                ["MawidFlow:Demo:Enabled"] = "false"
            });

        Assert.Throws<InvalidOperationException>(() => factory.CreateClient());
    }

    [Fact]
    public async Task EmptyDb_DemoDisabled_WeakPassword_FailsFast_WithoutLeakingPassword()
    {
        const string weakPassword = "short";

        await using var factory = new MawidFlowWebApplicationFactory(
            _fixture.ConnectionString,
            settings: new Dictionary<string, string?>
            {
                ["MawidFlow:Demo:Enabled"] = "false",
                ["Bootstrap:AdminEmail"] = "admin@mawidflow.test",
                ["Bootstrap:AdminPassword"] = weakPassword
            });

        var ex = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());
        Assert.Contains("PasswordTooShort", ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(weakPassword, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExistingUsers_DemoDisabled_DoesNothing()
    {
        var existingEmail = "existing@mawidflow.test";
        await using (var db = _fixture.CreateDbContext())
        {
            db.Users.Add(new ApplicationUser
            {
                Id = Guid.CreateVersion7(),
                UserName = existingEmail,
                NormalizedUserName = existingEmail.ToUpperInvariant(),
                Email = existingEmail,
                NormalizedEmail = existingEmail.ToUpperInvariant(),
                FullName = "Existing Staff",
                IsActive = true,
                CreatedAtUtc = new DateTime(2026, 12, 17, 10, 0, 0, DateTimeKind.Utc)
            });
            await db.SaveChangesAsync();
        }

        await using var factory = new MawidFlowWebApplicationFactory(
            _fixture.ConnectionString,
            settings: new Dictionary<string, string?>
            {
                ["MawidFlow:Demo:Enabled"] = "false"
            });

        using var _ = factory.CreateClient();

        await using var checkDb = _fixture.CreateDbContext();
        var users = await checkDb.Users.AsNoTracking().ToListAsync();
        var single = Assert.Single(users);
        Assert.Equal(existingEmail, single.Email);
    }

    [Fact]
    public async Task EmptyDb_DemoEnabled_DoesNothing()
    {
        await using var factory = new MawidFlowWebApplicationFactory(
            _fixture.ConnectionString,
            settings: new Dictionary<string, string?>
            {
                ["MawidFlow:Demo:Enabled"] = "true"
            });

        using var _ = factory.CreateClient();

        await using var checkDb = _fixture.CreateDbContext();
        Assert.Empty(await checkDb.Users.AsNoTracking().ToListAsync());
    }
}
