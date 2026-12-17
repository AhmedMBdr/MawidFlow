namespace MawidFlow.Domain.Common;

public sealed class SlotConflictException(string? detail = null)
    : DomainException(DomainErrors.SlotConflict(detail ?? "The selected time is no longer available."));

public sealed class ConcurrencyConflictException(string? detail = null)
    : DomainException(DomainErrors.ConcurrencyConflict(detail ?? "The resource was modified by another request."));

public sealed class DuplicateResourceException(string? detail = null)
    : DomainException(DomainErrors.DuplicateResource(detail ?? "A resource with the same unique key already exists."));

public sealed class ReferenceCodeCollisionException(string? detail = null)
    : DomainException(DomainErrors.DuplicateResource(detail ?? "Reference code collision."));

public sealed class CustomerPhoneCollisionException(string? detail = null)
    : DomainException(DomainErrors.DuplicateResource(detail ?? "Customer phone collision."));

public sealed class RateLimitedException(int retryAfterSeconds, string? detail = null)
    : DomainException(DomainErrors.RateLimited(detail ?? "Too many requests. Please retry later."))
{
    public int RetryAfterSeconds { get; } = Math.Max(1, retryAfterSeconds);
}
