using MawidFlow.Api.Security;
using MawidFlow.Application.Appointments;
using MawidFlow.Application.Scheduling;
using MawidFlow.Domain.Enums;
using Microsoft.AspNetCore.Http.HttpResults;

namespace MawidFlow.Api.Appointments;

/// <summary>
/// Minimal API endpoints for staff dashboard, staff scheduling slots, walk-in creation,
/// appointment listing/detail, lifecycle transitions, rescheduling, notes, and desk payments.
/// </summary>
public static class StaffAppointmentEndpoints
{
    public static WebApplication MapStaffAppointmentEndpoints(this WebApplication app)
    {
        app.MapGet("/api/admin/dashboard/today", GetTodayDashboardAsync)
            .RequireAuthorization(AuthorizationPolicies.StaffAny)
            .WithTags("StaffDashboard")
            .WithName("GetTodayDashboard")
            .WithSummary("Get today's business-local operational queue and role-scoped KPIs")
            .Produces<TodayDashboardResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        app.MapGet("/api/admin/slots", GetAdminSlotsAsync)
            .RequireAuthorization(AuthorizationPolicies.StaffDesk)
            .WithTags("Scheduling")
            .WithName("GetAdminSlots")
            .WithSummary("Get available staff appointment slots using staff scheduling rules")
            .Produces<PublicSlotsResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        var group = app.MapGroup("/api/admin/appointments")
            .WithTags("StaffAppointments");

        group.MapPost(string.Empty, CreateWalkInAsync)
            .RequireAuthorization(AuthorizationPolicies.StaffDesk)
            .WithRequestValidation<CreateWalkInAppointmentRequest>()
            .WithName("CreateWalkInAppointment")
            .WithSummary("Create a walk-in or phone appointment for an existing or new customer")
            .Produces<AppointmentDto>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapGet(string.Empty, ListAsync)
            .RequireAuthorization(AuthorizationPolicies.StaffAny)
            .WithName("ListAdminAppointments")
            .WithSummary("List appointments within a UTC range with role-scoped filtering and pagination")
            .Produces<AppointmentListResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapGet("/{id:guid}", GetByIdAsync)
            .RequireAuthorization(AuthorizationPolicies.StaffAny)
            .WithName("GetAdminAppointment")
            .WithSummary("Get appointment details with role-scoped field visibility")
            .Produces<AppointmentDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/{id:guid}/transitions", TransitionAsync)
            .RequireAuthorization(AuthorizationPolicies.StaffAny)
            .WithRequestValidation<TransitionAppointmentRequest>()
            .WithName("TransitionAppointment")
            .WithSummary("Transition an appointment's lifecycle status with optimistic concurrency check")
            .Produces<AppointmentDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapPut("/{id:guid}/schedule", RescheduleAsync)
            .RequireAuthorization(AuthorizationPolicies.StaffDesk)
            .WithRequestValidation<RescheduleAppointmentRequest>()
            .WithName("RescheduleAppointment")
            .WithSummary("Reschedule an active appointment to a new start time or provider")
            .Produces<AppointmentDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapPatch("/{id:guid}/notes", UpdateNotesAsync)
            .RequireAuthorization(AuthorizationPolicies.StaffAny)
            .WithRequestValidation<UpdateAppointmentNotesRequest>()
            .WithName("UpdateAppointmentNotes")
            .WithSummary("Update plain-text internal notes for an appointment")
            .Produces<AppointmentDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPatch("/{id:guid}/payment", UpdatePaymentAsync)
            .RequireAuthorization(AuthorizationPolicies.StaffDesk)
            .WithRequestValidation<UpdateAppointmentPaymentRequest>()
            .WithName("UpdateAppointmentPayment")
            .WithSummary("Manually update an appointment's desk payment status")
            .Produces<AppointmentDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return app;
    }

    private static async Task<Ok<TodayDashboardResponse>> GetTodayDashboardAsync(
        IStaffAppointmentService service,
        CancellationToken ct) =>
        TypedResults.Ok(await service.GetTodayDashboardAsync(ct));

    private static async Task<Ok<PublicSlotsResponse>> GetAdminSlotsAsync(
        Guid serviceId,
        Guid providerId,
        string? date,
        Guid? excludeAppointmentId,
        IAdminSlotService service,
        CancellationToken ct) =>
        TypedResults.Ok(await service.GetAdminSlotsAsync(
            serviceId,
            providerId,
            date ?? string.Empty,
            excludeAppointmentId,
            ct));

    private static async Task<Created<AppointmentDto>> CreateWalkInAsync(
        CreateWalkInAppointmentRequest request,
        IStaffAppointmentService service,
        CancellationToken ct)
    {
        var created = await service.CreateWalkInAsync(request, ct);
        return TypedResults.Created($"/api/admin/appointments/{created.Id}", created);
    }

    private static async Task<Ok<AppointmentListResponse>> ListAsync(
        DateTime? fromUtc,
        DateTime? toUtc,
        Guid? providerId,
        AppointmentStatus? status,
        string? search,
        IStaffAppointmentService service,
        CancellationToken ct,
        int page = 1,
        int pageSize = 25) =>
        TypedResults.Ok(await service.ListAsync(
            new AdminAppointmentListQuery(fromUtc, toUtc, providerId, status, search, page, pageSize),
            ct));

    private static async Task<Ok<AppointmentDto>> GetByIdAsync(
        Guid id,
        IStaffAppointmentService service,
        CancellationToken ct) =>
        TypedResults.Ok(await service.GetByIdAsync(id, ct));

    private static async Task<Ok<AppointmentDto>> TransitionAsync(
        Guid id,
        TransitionAppointmentRequest request,
        IStaffAppointmentService service,
        CancellationToken ct) =>
        TypedResults.Ok(await service.TransitionAsync(id, request, ct));

    private static async Task<Ok<AppointmentDto>> RescheduleAsync(
        Guid id,
        RescheduleAppointmentRequest request,
        IStaffAppointmentService service,
        CancellationToken ct) =>
        TypedResults.Ok(await service.RescheduleAsync(id, request, ct));

    private static async Task<Ok<AppointmentDto>> UpdateNotesAsync(
        Guid id,
        UpdateAppointmentNotesRequest request,
        IStaffAppointmentService service,
        CancellationToken ct) =>
        TypedResults.Ok(await service.UpdateNotesAsync(id, request, ct));

    private static async Task<Ok<AppointmentDto>> UpdatePaymentAsync(
        Guid id,
        UpdateAppointmentPaymentRequest request,
        IStaffAppointmentService service,
        CancellationToken ct) =>
        TypedResults.Ok(await service.UpdatePaymentAsync(id, request, ct));
}
