using MawidFlow.Api.Security;
using MawidFlow.Application.Catalog;
using Microsoft.AspNetCore.Http.HttpResults;

namespace MawidFlow.Api.Catalog;

/// <summary>
/// Minimal API endpoints for public and administrative service catalog (<c>/api/public/services</c>, <c>/api/admin/services</c>).
/// </summary>
public static class ServiceEndpoints
{
    public static WebApplication MapServiceEndpoints(this WebApplication app)
    {
        app.MapGet("/api/public/services", GetPublicAsync)
            .AllowAnonymous()
            .WithTags("Services")
            .WithName("GetPublicServices")
            .WithSummary("Get active services offered by at least one active provider")
            .Produces<IReadOnlyList<PublicServiceResponse>>(StatusCodes.Status200OK);

        var adminGroup = app.MapGroup("/api/admin/services")
            .WithTags("Services");

        adminGroup.MapGet(string.Empty, GetAdminAsync)
            .RequireAuthorization(AuthorizationPolicies.StaffDesk)
            .WithName("GetAdminServices")
            .WithSummary("Get all services for administrative and front-desk views")
            .Produces<IReadOnlyList<AdminServiceResponse>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        adminGroup.MapPost(string.Empty, CreateAsync)
            .RequireAuthorization(AuthorizationPolicies.AdminOnly)
            .WithRequestValidation<CreateServiceRequest>()
            .WithName("CreateService")
            .WithSummary("Create a new catalog service")
            .Produces<AdminServiceResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        adminGroup.MapPut("/{id:guid}", UpdateAsync)
            .RequireAuthorization(AuthorizationPolicies.AdminOnly)
            .WithRequestValidation<UpdateServiceRequest>()
            .WithName("UpdateService")
            .WithSummary("Update an existing catalog service")
            .Produces<AdminServiceResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }

    private static async Task<Ok<IReadOnlyList<PublicServiceResponse>>> GetPublicAsync(
        IServiceCatalogService service,
        CancellationToken ct) =>
        TypedResults.Ok(await service.GetPublicServicesAsync(ct));

    private static async Task<Ok<IReadOnlyList<AdminServiceResponse>>> GetAdminAsync(
        IServiceCatalogService service,
        CancellationToken ct) =>
        TypedResults.Ok(await service.GetAdminServicesAsync(ct));

    private static async Task<Created<AdminServiceResponse>> CreateAsync(
        CreateServiceRequest request,
        IServiceCatalogService service,
        CancellationToken ct)
    {
        var created = await service.CreateAsync(request, ct);
        return TypedResults.Created($"/api/admin/services/{created.Id}", created);
    }

    private static async Task<Ok<AdminServiceResponse>> UpdateAsync(
        Guid id,
        UpdateServiceRequest request,
        IServiceCatalogService service,
        CancellationToken ct) =>
        TypedResults.Ok(await service.UpdateAsync(id, request, ct));
}
