namespace MawidFlow.Api.Security;

/// <summary>
/// Canonical authorization policy names enforced on <c>/api/admin/*</c> endpoints (FR-050).
/// </summary>
public static class AuthorizationPolicies
{
    public const string AdminOnly = "AdminOnly";
    public const string StaffDesk = "StaffDesk";
    public const string StaffAny = "StaffAny";

    public static readonly IReadOnlySet<string> All =
        new HashSet<string>(StringComparer.Ordinal) { AdminOnly, StaffDesk, StaffAny };
}
