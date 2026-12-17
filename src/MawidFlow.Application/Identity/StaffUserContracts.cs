namespace MawidFlow.Application.Identity;

/// <summary>
/// Staff user projection returned by administrative user management endpoints (FR-047).
/// </summary>
public sealed record StaffUserResponse(
    Guid Id,
    string Email,
    string FullName,
    string Role,
    bool IsActive,
    Guid? ProviderId);

/// <summary>
/// Payload for creating a new staff user account (FR-047).
/// </summary>
public sealed record CreateStaffUserRequest(
    string Email,
    string FullName,
    string Role,
    string Password,
    bool IsActive = true);

/// <summary>
/// Payload for updating an existing staff user's profile, role, activation state, or email (FR-047, FR-052).
/// </summary>
public sealed record UpdateStaffUserRequest(
    string FullName,
    string Role,
    bool IsActive,
    string? Email = null);

/// <summary>
/// Payload for resetting a staff user's password (FR-047).
/// </summary>
public sealed record ResetStaffPasswordRequest(string Password);
