using MawidFlow.Application.Identity;
using MawidFlow.Domain.Common;
using MawidFlow.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace MawidFlow.Infrastructure.Identity;

/// <summary>
/// EF Core + ASP.NET Core Identity store for administrative staff user management (FR-047, FR-052).
/// </summary>
public sealed class IdentityStaffUserStore(
    AppDbContext db,
    UserManager<ApplicationUser> userManager,
    TimeProvider timeProvider) : IStaffUserStore
{
    public async Task<IReadOnlyList<StaffUserResponse>> ListAsync(CancellationToken ct = default)
    {
        return await (
                from u in db.Users.AsNoTracking()
                join ur in db.UserRoles.AsNoTracking() on u.Id equals ur.UserId
                join r in db.Roles.AsNoTracking() on ur.RoleId equals r.Id
                join p in db.Providers.AsNoTracking() on u.Id equals p.UserId into providerGroup
                from p in providerGroup.DefaultIfEmpty()
                orderby u.CreatedAtUtc, u.Id
                select new StaffUserResponse(
                    u.Id,
                    u.Email ?? string.Empty,
                    u.FullName,
                    r.Name ?? string.Empty,
                    u.IsActive,
                    p != null ? (Guid?)p.Id : null))
            .ToListAsync(ct);
    }

    public async Task<StaffUserResponse> CreateAsync(
        CreateStaffUserRequest request,
        CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var email = request.Email.Trim();
        var fullName = request.FullName.Trim();
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var createdAtUtc = new DateTime(now.Ticks - (now.Ticks % 10), DateTimeKind.Utc);

        var user = new ApplicationUser
        {
            Id = EntityId.New(),
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            LockoutEnabled = true,
            FullName = fullName,
            IsActive = request.IsActive,
            CreatedAtUtc = createdAtUtc
        };

        IdentityResult createResult;
        try
        {
            createResult = await userManager.CreateAsync(user, request.Password);
        }
        catch (Exception ex) when (PostgresExceptionTranslator.TryTranslate(ex, out var translated))
        {
            throw translated;
        }

        ThrowIfIdentityFailed(createResult, defaultField: "password");

        var roleResult = await userManager.AddToRoleAsync(user, request.Role);
        ThrowIfIdentityFailed(roleResult, defaultField: "role");

        await tx.CommitAsync(ct);

        return new StaffUserResponse(
            user.Id,
            user.Email,
            user.FullName,
            request.Role,
            user.IsActive,
            ProviderId: null);
    }

    public async Task<StaffUserResponse?> UpdateAsync(
        Guid id,
        UpdateStaffUserRequest request,
        CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var user = await userManager.FindByIdAsync(id.ToString());
        if (user is null)
        {
            return null;
        }

        var currentRoles = await userManager.GetRolesAsync(user);
        var currentRole = currentRoles.Count == 1 ? currentRoles[0] : currentRoles.FirstOrDefault();

        var linkedProviderId = await db.Providers
            .AsNoTracking()
            .Where(p => p.UserId == id)
            .Select(p => (Guid?)p.Id)
            .SingleOrDefaultAsync(ct);

        // Guard 1 (FR-052): linked provider user cannot be moved off the Provider role.
        if (linkedProviderId.HasValue
            && !string.Equals(request.Role, StaffRoles.Provider, StringComparison.Ordinal))
        {
            throw new DomainException(DomainErrors.ProviderUserLinked());
        }

        // Guard 2 (FR-052): last active Admin cannot be demoted or deactivated.
        var isActiveAdmin = string.Equals(currentRole, StaffRoles.Admin, StringComparison.Ordinal)
                            && user.IsActive;
        var isDemotingOrDeactivating = !string.Equals(request.Role, StaffRoles.Admin, StringComparison.Ordinal)
                                       || !request.IsActive;

        if (isActiveAdmin && isDemotingOrDeactivating)
        {
            const string adminNormalizedRole = "ADMIN";
            var activeAdminIds = await db.Database
                .SqlQuery<Guid>($"""
                    SELECT u."Id" AS "Value"
                    FROM "ApplicationUsers" u
                    INNER JOIN "AspNetUserRoles" ur ON u."Id" = ur."UserId"
                    INNER JOIN "AspNetRoles" r ON ur."RoleId" = r."Id"
                    WHERE r."NormalizedName" = {adminNormalizedRole} AND u."IsActive" = true
                    FOR UPDATE
                    """)
                .ToListAsync(ct);

            if (activeAdminIds.Count <= 1)
            {
                throw new DomainException(DomainErrors.LastAdmin());
            }
        }

        if (request.Email is not null)
        {
            var trimmedEmail = request.Email.Trim();
            if (!string.Equals(user.Email, trimmedEmail, StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    var emailResult = await userManager.SetEmailAsync(user, trimmedEmail);
                    ThrowIfIdentityFailed(emailResult, defaultField: "email");

                    var userNameResult = await userManager.SetUserNameAsync(user, trimmedEmail);
                    ThrowIfIdentityFailed(userNameResult, defaultField: "email");

                    user.EmailConfirmed = true;
                }
                catch (Exception ex) when (PostgresExceptionTranslator.TryTranslate(ex, out var translated))
                {
                    throw translated;
                }
            }
        }

        user.FullName = request.FullName.Trim();
        user.IsActive = request.IsActive;

        try
        {
            var updateResult = await userManager.UpdateAsync(user);
            ThrowIfIdentityFailed(updateResult, defaultField: "user");
        }
        catch (Exception ex) when (PostgresExceptionTranslator.TryTranslate(ex, out var translated))
        {
            throw translated;
        }

        if (currentRoles.Count != 1 || !string.Equals(currentRole, request.Role, StringComparison.Ordinal))
        {
            if (currentRoles.Count > 0)
            {
                var removeResult = await userManager.RemoveFromRolesAsync(user, currentRoles);
                ThrowIfIdentityFailed(removeResult, defaultField: "role");
            }

            var addRoleResult = await userManager.AddToRoleAsync(user, request.Role);
            ThrowIfIdentityFailed(addRoleResult, defaultField: "role");
        }

        if (!request.IsActive)
        {
            await RevokeActiveRefreshTokensAsync(user.Id, ct);
        }

        await tx.CommitAsync(ct);

        return new StaffUserResponse(
            user.Id,
            user.Email ?? string.Empty,
            user.FullName,
            request.Role,
            user.IsActive,
            linkedProviderId);
    }

    public async Task<StaffUserResponse?> ResetPasswordAsync(
        Guid id,
        ResetStaffPasswordRequest request,
        CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var user = await userManager.FindByIdAsync(id.ToString());
        if (user is null)
        {
            return null;
        }

        if (await userManager.HasPasswordAsync(user))
        {
            var removeResult = await userManager.RemovePasswordAsync(user);
            if (!removeResult.Succeeded)
            {
                await tx.RollbackAsync(ct);
                ThrowIfIdentityFailed(removeResult, defaultField: "password");
            }
        }

        var addResult = await userManager.AddPasswordAsync(user, request.Password);
        if (!addResult.Succeeded)
        {
            await tx.RollbackAsync(ct);
            ThrowIfIdentityFailed(addResult, defaultField: "password");
        }

        var lockoutResult = await userManager.SetLockoutEndDateAsync(user, null);
        ThrowIfIdentityFailed(lockoutResult, defaultField: "password");

        var resetFailedResult = await userManager.ResetAccessFailedCountAsync(user);
        ThrowIfIdentityFailed(resetFailedResult, defaultField: "password");

        await RevokeActiveRefreshTokensAsync(user.Id, ct);

        var roles = await userManager.GetRolesAsync(user);
        var role = roles.Count == 1 ? roles[0] : roles.FirstOrDefault() ?? string.Empty;

        var linkedProviderId = await db.Providers
            .AsNoTracking()
            .Where(p => p.UserId == id)
            .Select(p => (Guid?)p.Id)
            .SingleOrDefaultAsync(ct);

        await tx.CommitAsync(ct);

        return new StaffUserResponse(
            user.Id,
            user.Email ?? string.Empty,
            user.FullName,
            role,
            user.IsActive,
            linkedProviderId);
    }

    private Task RevokeActiveRefreshTokensAsync(Guid userId, CancellationToken ct)
    {
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        return db.RefreshTokens
            .Where(t => t.UserId == userId && t.RevokedAtUtc == null)
            .ExecuteUpdateAsync(
                s => s.SetProperty(t => t.RevokedAtUtc, t => t.CreatedAtUtc > nowUtc ? t.CreatedAtUtc : nowUtc),
                ct);
    }

    private static void ThrowIfIdentityFailed(IdentityResult result, string defaultField)
    {
        if (result.Succeeded)
        {
            return;
        }

        if (result.Errors.Any(e =>
                string.Equals(e.Code, "DuplicateEmail", StringComparison.Ordinal)
                || string.Equals(e.Code, "DuplicateUserName", StringComparison.Ordinal)))
        {
            throw new DuplicateResourceException("A staff user with this email already exists.");
        }

        var grouped = result.Errors
            .GroupBy(e => MapErrorField(e.Code, defaultField), StringComparer.Ordinal)
            .ToDictionary(
                g => g.Key,
                g => g.Select(e => e.Code).Distinct(StringComparer.Ordinal).ToArray(),
                StringComparer.Ordinal);

        throw new DomainException(DomainErrors.ValidationFailed(grouped));
    }

    private static string MapErrorField(string errorCode, string defaultField)
    {
        if (errorCode.StartsWith("Password", StringComparison.Ordinal))
        {
            return "password";
        }

        if (errorCode.Contains("Email", StringComparison.Ordinal)
            || errorCode.Contains("UserName", StringComparison.Ordinal))
        {
            return "email";
        }

        return defaultField;
    }
}
