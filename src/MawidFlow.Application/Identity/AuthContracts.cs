namespace MawidFlow.Application.Identity;

/// <summary>
/// Credentials submitted to <c>POST /api/auth/login</c>.
/// </summary>
/// <param name="Email">Staff account email address.</param>
/// <param name="Password">Staff account password.</param>
public sealed record LoginRequest(string Email, string Password);

/// <summary>
/// Authenticated staff profile returned inside <see cref="AuthResponse"/>.
/// </summary>
/// <param name="Id">Unique user identifier.</param>
/// <param name="FullName">Display name of the staff member.</param>
/// <param name="Role">Single assigned role (<see cref="StaffRoles"/>).</param>
/// <param name="ProviderId">Linked active provider identifier when <paramref name="Role"/> is <see cref="StaffRoles.Provider"/>.</param>
public sealed record AuthUserResponse(Guid Id, string FullName, string Role, Guid? ProviderId);

/// <summary>
/// Public authentication payload returned by login and refresh endpoints.
/// </summary>
/// <param name="AccessToken">Short-lived HS256 JWT access token.</param>
/// <param name="ExpiresAtUtc">UTC expiration timestamp of <paramref name="AccessToken"/>.</param>
/// <param name="User">Authenticated staff member details.</param>
public sealed record AuthResponse(string AccessToken, DateTime ExpiresAtUtc, AuthUserResponse User);

/// <summary>
/// Internal authentication result carrying both the HTTP response body and the raw refresh token for cookie issuance.
/// </summary>
/// <param name="Response">Client-facing authentication response.</param>
/// <param name="RefreshToken">Opaque raw refresh token to store in the <c>mwf_rt</c> cookie.</param>
/// <param name="RefreshTokenExpiresAtUtc">UTC expiration timestamp of the refresh token.</param>
public sealed record AuthSession(AuthResponse Response, string RefreshToken, DateTime RefreshTokenExpiresAtUtc);

/// <summary>
/// Generated JWT access token and its expiration instant.
/// </summary>
/// <param name="Token">Serialized JWT string.</param>
/// <param name="ExpiresAtUtc">UTC expiration timestamp of the token.</param>
public sealed record AccessToken(string Token, DateTime ExpiresAtUtc);

/// <summary>
/// Verified staff account summary returned by <see cref="IStaffAccountService"/>.
/// </summary>
/// <param name="UserId">Unique user identifier.</param>
/// <param name="FullName">Staff member display name.</param>
/// <param name="Role">Single valid staff role, or <see langword="null"/> if the user does not hold exactly one valid role.</param>
/// <param name="IsActive">Whether the account is enabled for sign-in.</param>
public sealed record StaffAccount(Guid UserId, string FullName, string? Role, bool IsActive);
