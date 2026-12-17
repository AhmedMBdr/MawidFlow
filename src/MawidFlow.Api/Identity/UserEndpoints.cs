using MawidFlow.Api.Security;
using MawidFlow.Application.Identity;
using Microsoft.AspNetCore.Http.HttpResults;

namespace MawidFlow.Api.Identity;

/// <summary>
/// Minimal API endpoints for administrative staff user management (<c>/api/admin/users</c>, FR-047, FR-052).
/// </summary>
public static class UserEndpoints
{
    public static WebApplication MapUserEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/admin/users")
            .WithTags("Users");

        group.MapGet(string.Empty, ListAsync)
            .RequireAuthorization(AuthorizationPolicies.AdminOnly)
            .WithName("ListStaffUsers")
            .WithSummary("List all staff users with their role and linked provider ID")
            .Produces<IReadOnlyList<StaffUserResponse>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapPost(string.Empty, CreateAsync)
            .RequireAuthorization(AuthorizationPolicies.AdminOnly)
            .WithRequestValidation<CreateStaffUserRequest>()
            .WithName("CreateStaffUser")
            .WithSummary("Create a new staff user account")
            .Produces<StaffUserResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPut("/{id:guid}", UpdateAsync)
            .RequireAuthorization(AuthorizationPolicies.AdminOnly)
            .WithRequestValidation<UpdateStaffUserRequest>()
            .WithName("UpdateStaffUser")
            .WithSummary("Update an existing staff user's profile, role, email, or active status")
            .Produces<StaffUserResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/{id:guid}/reset-password", ResetPasswordAsync)
            .RequireAuthorization(AuthorizationPolicies.AdminOnly)
            .WithRequestValidation<ResetStaffPasswordRequest>()
            .WithName("ResetStaffPassword")
            .WithSummary("Reset a staff user's password, clear lockout, and revoke active refresh tokens")
            .Produces<StaffUserResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }

    private static async Task<Ok<IReadOnlyList<StaffUserResponse>>> ListAsync(
        IStaffUserService service,
        CancellationToken ct) =>
        TypedResults.Ok(await service.ListAsync(ct));

    private static async Task<Created<StaffUserResponse>> CreateAsync(
        CreateStaffUserRequest request,
        IStaffUserService service,
        CancellationToken ct)
    {
        var created = await service.CreateAsync(request, ct);
        return TypedResults.Created($"/api/admin/users/{created.Id}", created);
    }

    private static async Task<Ok<StaffUserResponse>> UpdateAsync(
        Guid id,
        UpdateStaffUserRequest request,
        IStaffUserService service,
        CancellationToken ct) =>
        TypedResults.Ok(await service.UpdateAsync(id, request, ct));

    private static async Task<Ok<StaffUserResponse>> ResetPasswordAsync(
        Guid id,
        ResetStaffPasswordRequest request,
        IStaffUserService service,
        CancellationToken ct) =>
        TypedResults.Ok(await service.ResetPasswordAsync(id, request, ct));
}
