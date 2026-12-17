using MawidFlow.Application.Identity;
using MawidFlow.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace MawidFlow.Infrastructure.Identity;

public sealed class IdentityStaffAccountService(
    UserManager<ApplicationUser> userManager,
    IPasswordHasher<ApplicationUser> passwordHasher,
    AppDbContext db) : IStaffAccountService
{
    private static readonly Lazy<string> DummyPasswordHash = new(() =>
        new PasswordHasher<ApplicationUser>().HashPassword(new ApplicationUser(), "MawidFlow!DummyPassword#2026"));

    public async Task<StaffAccount?> VerifyPasswordAsync(string email, string password, CancellationToken ct)
    {
        var user = await userManager.FindByEmailAsync(email);
        if (user is null)
        {
            passwordHasher.VerifyHashedPassword(new ApplicationUser(), DummyPasswordHash.Value, password);
            return null;
        }

        if (await userManager.IsLockedOutAsync(user))
        {
            return null;
        }

        if (!await userManager.CheckPasswordAsync(user, password))
        {
            _ = await userManager.AccessFailedAsync(user);
            return null;
        }

        await userManager.ResetAccessFailedCountAsync(user);
        return await ToStaffAccountAsync(user);
    }

    public async Task<StaffAccount?> FindByIdAsync(Guid userId, CancellationToken ct)
    {
        var user = await userManager.FindByIdAsync(userId.ToString());
        return user is null ? null : await ToStaffAccountAsync(user);
    }

    public Task<Guid?> FindActiveProviderIdAsync(Guid userId, CancellationToken ct) =>
        db.Providers
            .Where(p => p.UserId == userId && p.IsActive)
            .Select(p => (Guid?)p.Id)
            .SingleOrDefaultAsync(ct);

    private async Task<StaffAccount> ToStaffAccountAsync(ApplicationUser user)
    {
        var roles = await userManager.GetRolesAsync(user);
        var role = roles.Count == 1 && StaffRoles.All.Contains(roles[0]) ? roles[0] : null;
        return new StaffAccount(user.Id, user.FullName, role, user.IsActive);
    }
}
