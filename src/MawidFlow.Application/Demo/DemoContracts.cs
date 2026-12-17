namespace MawidFlow.Application.Demo;

/// <summary>
/// Predefined staff personas available for one-click demo login.
/// </summary>
public enum DemoPersona
{
    Admin,
    Receptionist,
    DrSara
}

/// <summary>
/// Regional demo clinic profiles supported by <see cref="IDemoSeeder"/>.
/// </summary>
public enum DemoProfile
{
    Cairo,
    Riyadh
}

/// <summary>
/// Current demo mode status returned by <c>GET /api/demo/status</c>.
/// </summary>
public sealed record DemoStatusResponse(
    bool Enabled,
    DemoProfile Profile,
    DateTime? LastResetAtUtc);

/// <summary>
/// Request payload for <c>POST /api/demo/login</c>.
/// </summary>
public sealed record DemoLoginRequest(DemoPersona Persona);

/// <summary>
/// Request payload for <c>POST /api/demo/reset</c>.
/// </summary>
public sealed record DemoResetRequest(DemoProfile Profile);

/// <summary>
/// Response payload returned after a demo dataset reset completes.
/// </summary>
public sealed record DemoResetResponse(
    DemoProfile Profile,
    DateTime LastResetAtUtc);
