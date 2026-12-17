using Microsoft.AspNetCore.Authorization;

namespace MawidFlow.Api.Security;

/// <summary>
/// Startup guard verifying every <c>/api/admin/*</c> endpoint enforces a canonical authorization policy (FR-050).
/// </summary>
public static class AdminEndpointPolicyGuard
{
    private const string AdminPrefix = "/api/admin";

    public static IReadOnlyList<string> FindViolations(IEnumerable<Endpoint> endpoints)
    {
        var violations = new List<string>();

        foreach (var endpoint in endpoints.OfType<RouteEndpoint>())
        {
            var rawPattern = endpoint.RoutePattern.RawText;
            if (rawPattern is null || !rawPattern.StartsWith(AdminPrefix, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null)
            {
                violations.Add(rawPattern);
                continue;
            }

            var hasCanonicalPolicy = endpoint.Metadata
                .GetOrderedMetadata<IAuthorizeData>()
                .Any(a => a.Policy is not null && AuthorizationPolicies.All.Contains(a.Policy));

            if (!hasCanonicalPolicy)
            {
                violations.Add(rawPattern);
            }
        }

        return violations;
    }

    public static void EnsureCompliant(IEndpointRouteBuilder app)
    {
        var violations = FindViolations(app.DataSources.SelectMany(ds => ds.Endpoints));
        if (violations.Count > 0)
        {
            throw new InvalidOperationException(
                $"Admin endpoints missing AdminOnly/StaffDesk/StaffAny: {string.Join(", ", violations)}");
        }
    }
}
