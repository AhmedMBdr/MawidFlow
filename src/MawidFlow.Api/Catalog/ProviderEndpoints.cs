using MawidFlow.Api.Security;
using MawidFlow.Application.Catalog;
using Microsoft.AspNetCore.Http.HttpResults;

namespace MawidFlow.Api.Catalog;

/// <summary>
/// Minimal API endpoints for public and administrative provider catalog and service assignments
/// (<c>/api/public/services/{serviceId}/providers</c>, <c>/api/admin/providers</c>).
/// </summary>
public static class ProviderEndpoints
{
    public static WebApplication MapProviderEndpoints(this WebApplication app)
    {
        app.MapGet("/api/public/services/{serviceId:guid}/providers", GetPublicByServiceAsync)
            .AllowAnonymous()
            .WithTags("Providers")
            .WithName("GetPublicProvidersByService")
            .WithSummary("Get active providers offering an active service")
            .Produces<IReadOnlyList<PublicProviderResponse>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status404NotFound);

        var adminGroup = app.MapGroup("/api/admin/providers")
            .WithTags("Providers");

        adminGroup.MapGet(string.Empty, GetAdminAsync)
            .RequireAuthorization(AuthorizationPolicies.StaffDesk)
            .WithName("GetAdminProviders")
            .WithSummary("Get all providers and their assigned services for administrative and front-desk views")
            .Produces<IReadOnlyList<AdminProviderResponse>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        adminGroup.MapPost(string.Empty, CreateAsync)
            .RequireAuthorization(AuthorizationPolicies.AdminOnly)
            .WithRequestValidation<CreateProviderRequest>()
            .WithName("CreateProvider")
            .WithSummary("Create a new catalog provider")
            .Produces<AdminProviderResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        adminGroup.MapPut("/{id:guid}", UpdateAsync)
            .RequireAuthorization(AuthorizationPolicies.AdminOnly)
            .WithRequestValidation<UpdateProviderRequest>()
            .WithName("UpdateProvider")
            .WithSummary("Update an existing catalog provider")
            .Produces<AdminProviderResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        adminGroup.MapPut("/{id:guid}/services", ReplaceServicesAsync)
            .RequireAuthorization(AuthorizationPolicies.AdminOnly)
            .WithRequestValidation<ReplaceProviderServicesRequest>()
            .WithName("ReplaceProviderServices")
            .WithSummary("Replace all services assigned to a provider")
            .Produces<AdminProviderResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }

    private static async Task<Ok<IReadOnlyList<PublicProviderResponse>>> GetPublicByServiceAsync(
        Guid serviceId,
        IProviderCatalogService service,
        CancellationToken ct) =>
        TypedResults.Ok(await service.GetPublicByServiceAsync(serviceId, ct));

    private static async Task<Ok<IReadOnlyList<AdminProviderResponse>>> GetAdminAsync(
        IProviderCatalogService service,
        CancellationToken ct) =>
        TypedResults.Ok(await service.GetAdminProvidersAsync(ct));

    private static async Task<Created<AdminProviderResponse>> CreateAsync(
        CreateProviderRequest request,
        IProviderCatalogService service,
        CancellationToken ct)
    {
        var created = await service.CreateAsync(request, ct);
        return TypedResults.Created($"/api/admin/providers/{created.Id}", created);
    }

    private static async Task<Ok<AdminProviderResponse>> UpdateAsync(
        Guid id,
        UpdateProviderRequest request,
        IProviderCatalogService service,
        CancellationToken ct) =>
        TypedResults.Ok(await service.UpdateAsync(id, request, ct));

    private static async Task<Ok<AdminProviderResponse>> ReplaceServicesAsync(
        Guid id,
        ReplaceProviderServicesRequest request,
        IProviderCatalogService service,
        CancellationToken ct) =>
        TypedResults.Ok(await service.ReplaceServicesAsync(id, request, ct));
}
