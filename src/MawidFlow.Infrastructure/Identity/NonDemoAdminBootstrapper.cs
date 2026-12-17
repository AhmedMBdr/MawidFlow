using MawidFlow.Application.Common.Options;
using MawidFlow.Application.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace MawidFlow.Infrastructure.Identity;

public sealed class NonDemoAdminBootstrapper(
    IServiceScopeFactory scopeFactory,
    IOptions<MawidFlowOptions> options,
    IConfiguration configuration,
    TimeProvider time) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (options.Value.Demo.Enabled)
        {
            return;
        }

        await using var scope = scopeFactory.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        if (await userManager.Users.AnyAsync(cancellationToken))
        {
            return;
        }

        var email = configuration["Bootstrap:AdminEmail"];
        var password = configuration["Bootstrap:AdminPassword"];
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
        {
            throw new InvalidOperationException(
                "Bootstrap:AdminEmail and Bootstrap:AdminPassword must be set when Demo:Enabled=false and no users exist.");
        }

        var user = new ApplicationUser
        {
            Id = Guid.CreateVersion7(),
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            FullName = "Administrator",
            IsActive = true,
            CreatedAtUtc = time.GetUtcNow().UtcDateTime
        };

        EnsureSucceeded(await userManager.CreateAsync(user, password), "Failed to create bootstrap admin user");
        EnsureSucceeded(await userManager.AddToRoleAsync(user, StaffRoles.Admin), "Failed to assign Admin role to bootstrap user");
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private static void EnsureSucceeded(IdentityResult result, string prefix)
    {
        if (result.Succeeded)
        {
            return;
        }

        var codes = string.Join(", ", result.Errors.Select(e => e.Code));
        throw new InvalidOperationException($"{prefix}: {codes}");
    }
}
