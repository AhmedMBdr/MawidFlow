using System.Diagnostics.CodeAnalysis;
using MawidFlow.Domain.Common;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace MawidFlow.Infrastructure.Persistence;

/// <summary>
/// Translates PostgreSQL constraint violations and EF Core concurrency exceptions
/// into domain conflict exceptions per FR-027.
/// </summary>
public static class PostgresExceptionTranslator
{
    private const string ExclusionViolationSqlState = "23P01";
    private const string UniqueViolationSqlState = "23505";

    private const string AppointmentNoOverlapConstraint = "EX_Appointments_Provider_NoOverlap";
    private const string AppointmentReferenceCodeConstraint = "UX_Appointments_ReferenceCode";
    private const string CustomerPhoneConstraint = "UX_Customers_PhoneNormalized";
    private const string ProviderUserIdConstraint = "UX_Providers_UserId";
    private const string IdentityUserNameIndex = "UserNameIndex";
    private const string IdentityEmailIndex = "EmailIndex";

    public static bool TryTranslate(Exception exception, [NotNullWhen(true)] out DomainException? translated)
    {
        ArgumentNullException.ThrowIfNull(exception);

        switch (exception)
        {
            case DbUpdateConcurrencyException:
                translated = new ConcurrencyConflictException();
                return true;

            case PostgresException pgEx:
                translated = Translate(pgEx);
                return translated is not null;

            case DbUpdateException { InnerException: PostgresException innerPgEx }:
                translated = Translate(innerPgEx);
                return translated is not null;

            default:
                translated = null;
                return false;
        }
    }

    public static DomainException? Translate(PostgresException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return exception.SqlState switch
        {
            ExclusionViolationSqlState => string.Equals(
                exception.ConstraintName,
                AppointmentNoOverlapConstraint,
                StringComparison.Ordinal)
                ? new SlotConflictException()
                : new ConcurrencyConflictException(),

            UniqueViolationSqlState => exception.ConstraintName switch
            {
                AppointmentReferenceCodeConstraint => new ReferenceCodeCollisionException(),
                CustomerPhoneConstraint => new CustomerPhoneCollisionException(),
                ProviderUserIdConstraint or IdentityUserNameIndex or IdentityEmailIndex => new DuplicateResourceException(),
                _ => new ConcurrencyConflictException()
            },

            _ => null
        };
    }
}
