using MawidFlow.Api.Security;
using MawidFlow.Application.Customers;
using Microsoft.AspNetCore.Http.HttpResults;

namespace MawidFlow.Api.Customers;

/// <summary>
/// Minimal API endpoints for administrative customer directory search, profile detail,
/// and contact updates (<c>/api/admin/customers</c>).
/// </summary>
public static class CustomerEndpoints
{
    public static WebApplication MapCustomerEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/admin/customers")
            .WithTags("Customers");

        group.MapGet(string.Empty, ListAsync)
            .RequireAuthorization(AuthorizationPolicies.StaffDesk)
            .WithName("ListCustomers")
            .WithSummary("Search and paginate customers with no-show counts")
            .Produces<CustomerListResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapGet("/{id:guid}", GetByIdAsync)
            .RequireAuthorization(AuthorizationPolicies.StaffDesk)
            .WithName("GetCustomer")
            .WithSummary("Get customer profile and appointment history ordered newest first")
            .Produces<CustomerDetailDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPut("/{id:guid}", UpdateAsync)
            .RequireAuthorization(AuthorizationPolicies.StaffDesk)
            .WithRequestValidation<UpdateCustomerRequest>()
            .WithName("UpdateCustomer")
            .WithSummary("Update editable customer contact details")
            .Produces<CustomerDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }

    private static async Task<Ok<CustomerListResponse>> ListAsync(
        string? search,
        ICustomerService service,
        CancellationToken ct,
        int page = 1,
        int pageSize = 25) =>
        TypedResults.Ok(await service.ListAsync(search, page, pageSize, ct));

    private static async Task<Ok<CustomerDetailDto>> GetByIdAsync(
        Guid id,
        ICustomerService service,
        CancellationToken ct) =>
        TypedResults.Ok(await service.GetByIdAsync(id, ct));

    private static async Task<Ok<CustomerDto>> UpdateAsync(
        Guid id,
        UpdateCustomerRequest request,
        ICustomerService service,
        CancellationToken ct) =>
        TypedResults.Ok(await service.UpdateAsync(id, request, ct));
}
