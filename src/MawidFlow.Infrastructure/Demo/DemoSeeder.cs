using System.Data;
using MawidFlow.Application.Common.Options;
using MawidFlow.Application.Demo;
using MawidFlow.Application.Notifications;
using MawidFlow.Infrastructure.Identity;
using MawidFlow.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace MawidFlow.Infrastructure.Demo;

public sealed class DemoSeeder(
    AppDbContext db,
    UserManager<ApplicationUser> userManager,
    ITemplateRenderer templateRenderer,
    IOptions<MawidFlowOptions> options,
    IConfiguration configuration,
    TimeProvider timeProvider) : IDemoSeeder
{
    public async Task<bool> SeedIfEmptyAsync(CancellationToken ct = default)
    {
        if (await db.Providers.AnyAsync(ct) ||
            await db.Services.AnyAsync(ct) ||
            await db.Customers.AnyAsync(ct) ||
            await db.Appointments.AnyAsync(ct))
        {
            return false;
        }

        await ResetAsync(DemoProfile.Cairo, ct);
        return true;
    }

    public async Task ResetAsync(DemoProfile profile, CancellationToken ct = default)
    {
        var personaPassword = configuration["Demo:PersonaPassword"];
        if (string.IsNullOrWhiteSpace(personaPassword))
        {
            throw new InvalidOperationException("Demo:PersonaPassword must be configured when Demo:Enabled=true.");
        }

        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        var dataset = DemoProfileCatalog.Build(profile, nowUtc, templateRenderer, options.Value.PublicBaseUrl);

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);

        db.ChangeTracker.Clear();

        await db.NotificationLogs.ExecuteDeleteAsync(ct);
        await db.Appointments.ExecuteDeleteAsync(ct);
        await db.Customers.ExecuteDeleteAsync(ct);
        await db.BlockedTimeSlots.ExecuteDeleteAsync(ct);
        await db.WorkingHours.ExecuteDeleteAsync(ct);
        await db.ProviderServices.ExecuteDeleteAsync(ct);
        await db.Services.ExecuteDeleteAsync(ct);
        await db.Providers.ExecuteDeleteAsync(ct);

        var personaIds = DemoIds.AllPersonaUserIds;
        await db.RefreshTokens.Where(r => !personaIds.Contains(r.UserId)).ExecuteDeleteAsync(ct);
        await db.Users.Where(u => !personaIds.Contains(u.Id)).ExecuteDeleteAsync(ct);

        await db.Users
            .Where(u => personaIds.Contains(u.Id))
            .ExecuteUpdateAsync(s => s
                .SetProperty(u => u.UserName, u => "tmp-" + u.Id.ToString())
                .SetProperty(u => u.NormalizedUserName, u => "TMP-" + u.Id.ToString().ToUpper())
                .SetProperty(u => u.Email, u => "tmp-" + u.Id.ToString() + "@demo.invalid")
                .SetProperty(u => u.NormalizedEmail, u => "TMP-" + u.Id.ToString().ToUpper() + "@DEMO.INVALID"), ct);

        foreach (var spec in DemoProfileCatalog.Personas)
        {
            await RestorePersonaAsync(spec, personaPassword, nowUtc);
        }

        var settings = await db.BusinessSettings.FirstOrDefaultAsync(s => s.Id == 1, ct);
        if (settings is null)
        {
            db.BusinessSettings.Add(dataset.Settings);
        }
        else
        {
            settings.NameAr = dataset.Settings.NameAr;
            settings.NameEn = dataset.Settings.NameEn;
            settings.LogoUrl = dataset.Settings.LogoUrl;
            settings.PrimaryColor = dataset.Settings.PrimaryColor;
            settings.TimeZoneId = dataset.Settings.TimeZoneId;
            settings.DefaultLocale = dataset.Settings.DefaultLocale;
            settings.Currency = dataset.Settings.Currency;
            settings.WhatsAppNumber = dataset.Settings.WhatsAppNumber;
            settings.CancellationCutoffHours = dataset.Settings.CancellationCutoffHours;
            settings.TerminologyPreset = dataset.Settings.TerminologyPreset;
            settings.UpdatedAtUtc = nowUtc;
        }

        db.Providers.AddRange(dataset.Providers);
        db.Services.AddRange(dataset.Services);
        db.ProviderServices.AddRange(dataset.ProviderServices);
        db.WorkingHours.AddRange(dataset.WorkingHours);
        db.BlockedTimeSlots.AddRange(dataset.BlockedTimeSlots);
        db.Customers.AddRange(dataset.Customers);
        db.Appointments.AddRange(dataset.Appointments);
        db.NotificationLogs.AddRange(dataset.NotificationLogs);

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private async Task RestorePersonaAsync(DemoPersonaSpec spec, string personaPassword, DateTime nowUtc)
    {
        var user = await userManager.FindByIdAsync(spec.UserId.ToString());
        if (user is null)
        {
            user = new ApplicationUser
            {
                Id = spec.UserId,
                UserName = spec.Email,
                Email = spec.Email,
                EmailConfirmed = true,
                FullName = spec.FullName,
                IsActive = true,
                LockoutEnabled = true,
                CreatedAtUtc = nowUtc
            };

            EnsureSucceeded(await userManager.CreateAsync(user, personaPassword), $"Failed to create demo user {spec.UserId}");
            EnsureSucceeded(await userManager.AddToRoleAsync(user, spec.Role), $"Failed to assign role to demo user {spec.UserId}");
            return;
        }

        user.UserName = spec.Email;
        user.Email = spec.Email;
        user.EmailConfirmed = true;
        user.FullName = spec.FullName;
        user.IsActive = true;
        user.LockoutEnabled = true;
        user.LockoutEnd = null;
        user.AccessFailedCount = 0;

        if (await userManager.HasPasswordAsync(user))
        {
            EnsureSucceeded(await userManager.RemovePasswordAsync(user), $"Failed to remove password for demo user {spec.UserId}");
        }

        EnsureSucceeded(await userManager.AddPasswordAsync(user, personaPassword), $"Failed to set password for demo user {spec.UserId}");
        EnsureSucceeded(await userManager.UpdateAsync(user), $"Failed to update demo user {spec.UserId}");

        var currentRoles = await userManager.GetRolesAsync(user);
        var extraRoles = currentRoles.Where(r => !string.Equals(r, spec.Role, StringComparison.Ordinal)).ToArray();
        if (extraRoles.Length > 0)
        {
            EnsureSucceeded(await userManager.RemoveFromRolesAsync(user, extraRoles), $"Failed to remove extra roles from demo user {spec.UserId}");
        }

        if (!currentRoles.Contains(spec.Role, StringComparer.Ordinal))
        {
            EnsureSucceeded(await userManager.AddToRoleAsync(user, spec.Role), $"Failed to assign role to demo user {spec.UserId}");
        }
    }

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
