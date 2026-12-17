using MawidFlow.Domain.Common;
using MawidFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace MawidFlow.UnitTests.Infrastructure;

public sealed class PostgresExceptionTranslatorTests
{
    [Fact]
    public void TryTranslate_ExclusionViolationOnAppointmentNoOverlap_ReturnsSlotConflict()
    {
        var pgEx = CreatePostgresException("23P01", "EX_Appointments_Provider_NoOverlap");

        var handled = PostgresExceptionTranslator.TryTranslate(pgEx, out var translated);

        Assert.True(handled);
        var slotConflict = Assert.IsType<SlotConflictException>(translated);
        Assert.Equal(409, slotConflict.Error.Status);
        Assert.Equal("slot-conflict", slotConflict.Error.Code);
    }

    [Fact]
    public void TryTranslate_DbUpdateExceptionWrappingAppointmentNoOverlap_ReturnsSlotConflict()
    {
        var pgEx = CreatePostgresException("23P01", "EX_Appointments_Provider_NoOverlap");
        var dbEx = new DbUpdateException("Update failed", pgEx);

        var handled = PostgresExceptionTranslator.TryTranslate(dbEx, out var translated);

        Assert.True(handled);
        var slotConflict = Assert.IsType<SlotConflictException>(translated);
        Assert.Equal(409, slotConflict.Error.Status);
        Assert.Equal("slot-conflict", slotConflict.Error.Code);
    }

    [Theory]
    [InlineData("EX_Other_Constraint")]
    [InlineData("ex_appointments_provider_nooverlap")]
    [InlineData(null)]
    public void TryTranslate_ExclusionViolationOnOtherOrNullConstraint_ReturnsConcurrencyConflict(string? constraintName)
    {
        var pgEx = CreatePostgresException("23P01", constraintName);
        var dbEx = new DbUpdateException("Update failed", pgEx);

        var directResult = PostgresExceptionTranslator.Translate(pgEx);
        var handled = PostgresExceptionTranslator.TryTranslate(dbEx, out var translated);

        Assert.IsType<ConcurrencyConflictException>(directResult);
        Assert.IsNotType<SlotConflictException>(directResult);
        Assert.True(handled);
        var conflict = Assert.IsType<ConcurrencyConflictException>(translated);
        Assert.IsNotType<SlotConflictException>(translated);
        Assert.Equal(409, conflict.Error.Status);
        Assert.Equal("concurrency-conflict", conflict.Error.Code);
    }

    [Fact]
    public void TryTranslate_UniqueViolationOnAppointmentReferenceCode_ReturnsReferenceCodeCollision()
    {
        var pgEx = CreatePostgresException("23505", "UX_Appointments_ReferenceCode");
        var dbEx = new DbUpdateException("Update failed", pgEx);

        var directResult = PostgresExceptionTranslator.Translate(pgEx);
        var handled = PostgresExceptionTranslator.TryTranslate(dbEx, out var translated);

        Assert.IsType<ReferenceCodeCollisionException>(directResult);
        Assert.IsNotType<SlotConflictException>(directResult);
        Assert.True(handled);
        var collision = Assert.IsType<ReferenceCodeCollisionException>(translated);
        Assert.IsNotType<SlotConflictException>(translated);
        Assert.Equal(409, collision.Error.Status);
        Assert.Equal("duplicate-resource", collision.Error.Code);
    }

    [Fact]
    public void TryTranslate_UniqueViolationOnCustomerPhoneNormalized_ReturnsCustomerPhoneCollision()
    {
        var pgEx = CreatePostgresException("23505", "UX_Customers_PhoneNormalized");
        var dbEx = new DbUpdateException("Update failed", pgEx);

        var directResult = PostgresExceptionTranslator.Translate(pgEx);
        var handled = PostgresExceptionTranslator.TryTranslate(dbEx, out var translated);

        Assert.IsType<CustomerPhoneCollisionException>(directResult);
        Assert.IsNotType<SlotConflictException>(directResult);
        Assert.True(handled);
        var collision = Assert.IsType<CustomerPhoneCollisionException>(translated);
        Assert.IsNotType<SlotConflictException>(translated);
        Assert.Equal(409, collision.Error.Status);
        Assert.Equal("duplicate-resource", collision.Error.Code);
    }

    [Theory]
    [InlineData("UX_Providers_UserId")]
    [InlineData("UserNameIndex")]
    [InlineData("EmailIndex")]
    public void TryTranslate_UniqueViolationOnProviderOrIdentityKeys_ReturnsDuplicateResource(string constraintName)
    {
        var pgEx = CreatePostgresException("23505", constraintName);
        var dbEx = new DbUpdateException("Update failed", pgEx);

        var directResult = PostgresExceptionTranslator.Translate(pgEx);
        var handled = PostgresExceptionTranslator.TryTranslate(dbEx, out var translated);

        Assert.IsType<DuplicateResourceException>(directResult);
        Assert.IsNotType<SlotConflictException>(directResult);
        Assert.True(handled);
        var duplicate = Assert.IsType<DuplicateResourceException>(translated);
        Assert.IsNotType<SlotConflictException>(translated);
        Assert.Equal(409, duplicate.Error.Status);
        Assert.Equal("duplicate-resource", duplicate.Error.Code);
    }

    [Theory]
    [InlineData("UX_WorkingHours_Provider_Day_Start")]
    [InlineData("UX_RefreshTokens_TokenHash")]
    [InlineData("unknown_constraint")]
    [InlineData("ux_appointments_referencecode")]
    [InlineData(null)]
    public void TryTranslate_UniqueViolationOnOtherOrNullConstraint_ReturnsConcurrencyConflict(string? constraintName)
    {
        var pgEx = CreatePostgresException("23505", constraintName);
        var dbEx = new DbUpdateException("Update failed", pgEx);

        var directResult = PostgresExceptionTranslator.Translate(pgEx);
        var handled = PostgresExceptionTranslator.TryTranslate(dbEx, out var translated);

        Assert.IsType<ConcurrencyConflictException>(directResult);
        Assert.IsNotType<SlotConflictException>(directResult);
        Assert.True(handled);
        var conflict = Assert.IsType<ConcurrencyConflictException>(translated);
        Assert.IsNotType<SlotConflictException>(translated);
        Assert.Equal(409, conflict.Error.Status);
        Assert.Equal("concurrency-conflict", conflict.Error.Code);
    }

    [Fact]
    public void TryTranslate_DbUpdateConcurrencyException_ReturnsConcurrencyConflict()
    {
        var ex = new DbUpdateConcurrencyException("Optimistic concurrency failure");

        var handled = PostgresExceptionTranslator.TryTranslate(ex, out var translated);

        Assert.True(handled);
        var conflict = Assert.IsType<ConcurrencyConflictException>(translated);
        Assert.Equal(409, conflict.Error.Status);
        Assert.Equal("concurrency-conflict", conflict.Error.Code);
    }

    [Theory]
    [InlineData("23503")]
    [InlineData("23514")]
    [InlineData("08006")]
    public void TryTranslate_UnmappedSqlState_ReturnsFalseAndNull(string sqlState)
    {
        var pgEx = CreatePostgresException(sqlState, "FK_Some_Constraint");
        var dbEx = new DbUpdateException("Update failed", pgEx);

        Assert.Null(PostgresExceptionTranslator.Translate(pgEx));
        Assert.False(PostgresExceptionTranslator.TryTranslate(pgEx, out var directTranslated));
        Assert.Null(directTranslated);

        Assert.False(PostgresExceptionTranslator.TryTranslate(dbEx, out var wrappedTranslated));
        Assert.Null(wrappedTranslated);
    }

    [Fact]
    public void TryTranslate_NonPostgresExceptions_ReturnsFalseAndNull()
    {
        var invalidOp = new InvalidOperationException("Some invalid operation");
        var dbExNoInner = new DbUpdateException("Update failed");
        var dbExNonPgInner = new DbUpdateException("Update failed", invalidOp);

        Assert.False(PostgresExceptionTranslator.TryTranslate(invalidOp, out var t1));
        Assert.Null(t1);

        Assert.False(PostgresExceptionTranslator.TryTranslate(dbExNoInner, out var t2));
        Assert.Null(t2);

        Assert.False(PostgresExceptionTranslator.TryTranslate(dbExNonPgInner, out var t3));
        Assert.Null(t3);
    }

    private static PostgresException CreatePostgresException(string sqlState, string? constraintName) =>
        new(
            messageText: "Simulated PostgreSQL error",
            severity: "ERROR",
            invariantSeverity: "ERROR",
            sqlState: sqlState,
            constraintName: constraintName);
}
