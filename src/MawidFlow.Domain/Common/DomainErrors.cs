namespace MawidFlow.Domain.Common;

public static class DomainErrors
{
    public static DomainError ValidationFailed(string detail = "One or more validation errors occurred.") =>
        new("validation-failed", "Validation Failed", 400, detail);

    public static DomainError ValidationFailed(
        IReadOnlyDictionary<string, string[]> errors,
        string detail = "One or more validation errors occurred.") =>
        new(
            "validation-failed",
            "Validation Failed",
            400,
            detail,
            new Dictionary<string, object?> { ["errors"] = errors });

    public static DomainError Unauthenticated(string detail = "Authentication is required.") =>
        new("unauthenticated", "Unauthenticated", 401, detail);

    public static DomainError Forbidden(string detail = "You are not allowed to perform this action.") =>
        new("forbidden", "Forbidden", 403, detail);

    public static DomainError NotFound(string detail = "The requested resource was not found.") =>
        new("not-found", "Not Found", 404, detail);

    public static DomainError SlotConflict(string detail = "The selected time is no longer available.") =>
        new("slot-conflict", "Slot Conflict", 409, detail);

    public static DomainError SlotConflict(
        IReadOnlyList<SlotAlternative> alternatives,
        string detail = "Another booking took this slot moments ago.") =>
        new(
            "slot-conflict",
            "The selected time is no longer available.",
            409,
            detail,
            new Dictionary<string, object?> { ["alternatives"] = alternatives });

    public static DomainError ConcurrencyConflict(string detail = "The resource was modified by another request.") =>
        new("concurrency-conflict", "Concurrency Conflict", 409, detail);

    public static DomainError InvalidTransition(string detail = "The requested status transition is not allowed.") =>
        new("invalid-transition", "Invalid Transition", 409, detail);

    public static DomainError DuplicateResource(string detail = "A resource with the same unique key already exists.") =>
        new("duplicate-resource", "Duplicate Resource", 409, detail);

    public static DomainError BlockOverlapsAppointments(
        IReadOnlyList<AppointmentConflict> conflicts,
        string detail = "The requested block overlaps active appointments.") =>
        new(
            "block-overlaps-appointments",
            "Block Overlaps Appointments",
            409,
            detail,
            new Dictionary<string, object?> { ["conflicts"] = conflicts });

    public static DomainError ProviderHasFutureAppointments(
        IReadOnlyList<AppointmentConflict> conflicts,
        string detail = "Cannot deactivate provider with future active appointments.") =>
        new(
            "provider-has-future-appointments",
            "Provider Has Future Appointments",
            409,
            detail,
            new Dictionary<string, object?> { ["conflicts"] = conflicts });

    public static DomainError LastAdmin(string detail = "Cannot demote or deactivate the last active admin.") =>
        new("last-admin", "Last Admin", 409, detail);

    public static DomainError ProviderUserLinked(string detail = "Unlink the provider profile before changing this user's role.") =>
        new("provider-user-linked", "Provider User Linked", 409, detail);

    public static DomainError SlotUnavailable(string detail = "The selected time slot is unavailable.") =>
        new("slot-unavailable", "Slot Unavailable", 422, detail);

    public static DomainError ProviderServiceMismatch(string detail = "The selected provider does not offer the selected service, or one of them is inactive.") =>
        new("provider-service-mismatch", "Provider Service Mismatch", 422, detail);

    public static DomainError ProviderRoleRequired(string detail = "Only users with the Provider role can be linked to a provider.") =>
        new("provider-role-required", "Provider Role Required", 422, detail);

    public static DomainError TransitionGuardFailed(string detail = "The transition guard condition was not met.") =>
        new("transition-guard-failed", "Transition Guard Failed", 422, detail);

    public static DomainError CancellationCutoffPassed(string detail = "The cancellation cutoff window has passed.") =>
        new("cancellation-cutoff-passed", "Cancellation Cutoff Passed", 422, detail);

    public static DomainError RateLimited(string detail = "Too many requests. Please retry later.") =>
        new("rate-limited", "Too Many Requests", 429, detail);
}
