namespace MawidFlow.Domain.Common;

public static class DomainErrors
{
    public static DomainError ValidationFailed(string detail = "One or more validation errors occurred.") =>
        new("validation-failed", "Validation Failed", 400, detail);

    public static DomainError Forbidden(string detail = "You are not allowed to perform this action.") =>
        new("forbidden", "Forbidden", 403, detail);

    public static DomainError NotFound(string detail = "The requested resource was not found.") =>
        new("not-found", "Not Found", 404, detail);

    public static DomainError SlotConflict(string detail = "The selected time is no longer available.") =>
        new("slot-conflict", "Slot Conflict", 409, detail);

    public static DomainError ConcurrencyConflict(string detail = "The resource was modified by another request.") =>
        new("concurrency-conflict", "Concurrency Conflict", 409, detail);

    public static DomainError InvalidTransition(string detail = "The requested status transition is not allowed.") =>
        new("invalid-transition", "Invalid Transition", 409, detail);

    public static DomainError DuplicateResource(string detail = "A resource with the same unique key already exists.") =>
        new("duplicate-resource", "Duplicate Resource", 409, detail);

    public static DomainError SlotUnavailable(string detail = "The selected time slot is unavailable.") =>
        new("slot-unavailable", "Slot Unavailable", 422, detail);

    public static DomainError TransitionGuardFailed(string detail = "The transition guard condition was not met.") =>
        new("transition-guard-failed", "Transition Guard Failed", 422, detail);

    public static DomainError CancellationCutoffPassed(string detail = "The cancellation cutoff window has passed.") =>
        new("cancellation-cutoff-passed", "Cancellation Cutoff Passed", 422, detail);
}
