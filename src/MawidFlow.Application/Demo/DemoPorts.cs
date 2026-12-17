using MawidFlow.Application.Identity;

namespace MawidFlow.Application.Demo;

/// <summary>
/// In-memory synchronization and cooldown tracking for demo dataset resets.
/// </summary>
public interface IDemoResetState
{
    DateTime? LastResetAtUtc { get; }
    Task<IDisposable> AcquireLockAsync(CancellationToken ct = default);
    void RecordReset(DateTime resetAtUtc);
}

/// <summary>
/// Persistence-backed demo dataset seeder and resetter.
/// </summary>
public interface IDemoSeeder
{
    Task ResetAsync(DemoProfile profile, CancellationToken ct = default);
    Task<bool> SeedIfEmptyAsync(CancellationToken ct = default);
}

/// <summary>
/// Application service orchestrating demo status, persona login, and dataset resets.
/// </summary>
public interface IDemoService
{
    Task<DemoStatusResponse> GetStatusAsync(CancellationToken ct = default);
    Task<AuthSession> LoginPersonaAsync(DemoLoginRequest request, string? clientIp, CancellationToken ct = default);
    Task<DemoResetResponse> ResetAsync(DemoResetRequest request, CancellationToken ct = default);
    Task<DemoResetResponse> ResetCurrentProfileInternalAsync(CancellationToken ct = default);
}
