using MawidFlow.Application.Booking;
using MawidFlow.Application.Common.Options;
using MawidFlow.Application.Identity;
using MawidFlow.Application.Settings;
using MawidFlow.Domain.Common;

namespace MawidFlow.Application.Demo;

/// <summary>
/// Orchestrates demo status queries, one-click persona login, and serialized demo resets.
/// </summary>
public sealed class DemoService(
    IAuthService authService,
    IBusinessSettingsService settingsService,
    IBusinessSettingsCache settingsCache,
    IBookingIdempotencyStore idempotencyStore,
    IManageLookupLockoutStore lockoutStore,
    IDemoSeeder seeder,
    IDemoResetState resetState,
    TimeProvider timeProvider,
    MawidFlowOptions options) : IDemoService
{
    public async Task<DemoStatusResponse> GetStatusAsync(CancellationToken ct = default)
    {
        var settings = await settingsService.GetCurrentAsync(ct);
        return new DemoStatusResponse(
            options.Demo.Enabled,
            MapProfile(settings.TimeZoneId),
            resetState.LastResetAtUtc);
    }

    public Task<AuthSession> LoginPersonaAsync(
        DemoLoginRequest request,
        string? clientIp,
        CancellationToken ct = default) =>
        authService.IssueSessionForUserAsync(DemoIds.GetPersonaUserId(request.Persona), clientIp, ct);

    public async Task<DemoResetResponse> ResetAsync(DemoResetRequest request, CancellationToken ct = default)
    {
        using var _ = await resetState.AcquireLockAsync(ct);

        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        var cooldown = TimeSpan.FromSeconds(options.Demo.ResetCooldownSeconds);
        if (resetState.LastResetAtUtc is { } lastResetAtUtc)
        {
            var elapsed = nowUtc - lastResetAtUtc;
            if (elapsed < cooldown)
            {
                var retryAfterSeconds = (int)Math.Ceiling((cooldown - elapsed).TotalSeconds);
                throw new RateLimitedException(retryAfterSeconds, "Demo reset is on cooldown. Please retry later.");
            }
        }

        return await ExecuteResetAsync(request.Profile, ct);
    }

    public async Task<DemoResetResponse> ResetCurrentProfileInternalAsync(CancellationToken ct = default)
    {
        using var _ = await resetState.AcquireLockAsync(ct);

        var settings = await settingsService.GetCurrentAsync(ct);
        var profile = MapProfile(settings.TimeZoneId);
        return await ExecuteResetAsync(profile, ct);
    }

    private async Task<DemoResetResponse> ExecuteResetAsync(DemoProfile profile, CancellationToken ct)
    {
        await seeder.ResetAsync(profile, ct);
        settingsCache.Evict();
        idempotencyStore.Clear();
        lockoutStore.Clear();

        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        resetState.RecordReset(nowUtc);
        return new DemoResetResponse(profile, nowUtc);
    }

    private static DemoProfile MapProfile(string timeZoneId) =>
        string.Equals(timeZoneId, "Asia/Riyadh", StringComparison.OrdinalIgnoreCase)
            ? DemoProfile.Riyadh
            : DemoProfile.Cairo;
}
