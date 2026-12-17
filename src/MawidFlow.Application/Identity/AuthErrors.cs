using MawidFlow.Domain.Common;

namespace MawidFlow.Application.Identity;

/// <summary>
/// Curated authentication and authorization errors mapped to RFC 9457 ProblemDetails.
/// </summary>
public static class AuthErrors
{
    public static readonly DomainError InvalidCredentials = new(
        "invalid-credentials",
        "Invalid credentials",
        401,
        "The email or password is incorrect.");

    public static readonly DomainError RefreshTokenInvalid = new(
        "refresh-token-invalid",
        "Invalid refresh token",
        401,
        "Your session has expired. Please sign in again.");

    public static readonly DomainError Unauthenticated = new(
        "unauthenticated",
        "Unauthenticated",
        401,
        "Authentication is required.");

    public static readonly DomainError ProviderNotLinked =
        DomainErrors.Forbidden("Account not linked to an active provider");
}
