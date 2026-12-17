using MawidFlow.Domain.Entities;
using MawidFlow.Infrastructure.Identity;
using MawidFlow.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MawidFlow.IntegrationTests.Identity;

public enum ProviderLink
{
    None,
    Active,
    Inactive
}

public sealed record SeededUser(Guid Id, string Email, string Password, Guid? ProviderId);

public static class IdentityTestData
{
    public const string DefaultPassword = "Passw0rd!";

    public static async Task<SeededUser> CreateUserAsync(
        IServiceProvider sp,
        string role,
        bool isActive = true,
        ProviderLink link = ProviderLink.None)
    {
        await using var scope = sp.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var time = scope.ServiceProvider.GetRequiredService<TimeProvider>();

        var email = $"staff-{Guid.NewGuid():N}@mawidflow.test";
        var now = time.GetUtcNow().UtcDateTime;

        var user = new ApplicationUser
        {
            Id = Guid.CreateVersion7(),
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            FullName = $"Staff {role}",
            IsActive = isActive,
            CreatedAtUtc = now
        };

        var createResult = await userManager.CreateAsync(user, DefaultPassword);
        Assert.True(createResult.Succeeded, string.Join(",", createResult.Errors.Select(e => e.Code)));

        var roleResult = await userManager.AddToRoleAsync(user, role);
        Assert.True(roleResult.Succeeded, string.Join(",", roleResult.Errors.Select(e => e.Code)));

        Guid? providerId = null;
        if (link != ProviderLink.None)
        {
            providerId = Guid.CreateVersion7();
            db.Providers.Add(new Provider
            {
                Id = providerId.Value,
                UserId = user.Id,
                NameAr = "د. اختبار",
                NameEn = "Dr. Test",
                IsActive = link == ProviderLink.Active,
                CreatedAtUtc = now
            });
            await db.SaveChangesAsync();
        }

        return new SeededUser(user.Id, email, DefaultPassword, providerId);
    }
}
