using System.Net;
using System.Text.Json;
using MawidFlow.Domain.Entities;
using MawidFlow.Domain.Enums;
using MawidFlow.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace MawidFlow.IntegrationTests.Infrastructure;

public sealed class MigrationAndHealthTests(PostgresTestFixture fixture)
    : IClassFixture<PostgresTestFixture>
{
    [Fact]
    public async Task Migration_CreatesExclusionConstraint_AndSeedsRolesAndSettings()
    {
        await using (var conn = new NpgsqlConnection(fixture.ConnectionString))
        {
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT contype::text
                FROM pg_constraint
                WHERE conname = 'EX_Appointments_Provider_NoOverlap';
                """;
            var contype = await cmd.ExecuteScalarAsync() as string;
            Assert.Equal("x", contype);
        }

        await using var db = fixture.CreateDbContext();

        var roleNames = await db.Roles
            .AsNoTracking()
            .Select(r => r.Name)
            .ToListAsync();

        Assert.Contains("Admin", roleNames);
        Assert.Contains("Receptionist", roleNames);
        Assert.Contains("Provider", roleNames);

        var settings = await db.BusinessSettings
            .AsNoTracking()
            .SingleAsync(s => s.Id == 1);

        Assert.Equal("Africa/Cairo", settings.TimeZoneId);
    }

    [Fact]
    public async Task ExclusionConstraint_RejectsOverlappingActiveAppointments_With23P01()
    {
        await using var db = fixture.CreateDbContext();
        var now = DateTime.UtcNow;

        var provider = new Provider
        {
            Id = Guid.CreateVersion7(),
            NameAr = "د. أحمد",
            NameEn = "Dr. Ahmed",
            CreatedAtUtc = now
        };

        var service = new Service
        {
            Id = Guid.CreateVersion7(),
            NameAr = "استشارة",
            NameEn = "Consultation",
            DurationMinutes = 30,
            BufferMinutes = 15,
            Price = 200m,
            CreatedAtUtc = now
        };

        var customer = new Customer
        {
            Id = Guid.CreateVersion7(),
            FullName = "Test Customer",
            PhoneNormalized = "+201000000001",
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        db.Providers.Add(provider);
        db.Services.Add(service);
        db.Customers.Add(customer);

        var baseStart = new DateTime(2026, 12, 20, 10, 0, 0, DateTimeKind.Utc);
        db.Appointments.Add(new Appointment
        {
            Id = Guid.CreateVersion7(),
            ReferenceCode = "MWF-2026-0001",
            CustomerId = customer.Id,
            ProviderId = provider.Id,
            ServiceId = service.Id,
            StartUtc = baseStart,
            EndUtc = baseStart.AddMinutes(30),
            BufferEndUtc = baseStart.AddMinutes(45),
            Status = AppointmentStatus.Confirmed,
            PaymentStatus = PaymentStatus.Unpaid,
            PriceSnapshot = 200m,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        });

        await db.SaveChangesAsync();

        db.Appointments.Add(new Appointment
        {
            Id = Guid.CreateVersion7(),
            ReferenceCode = "MWF-2026-0002",
            CustomerId = customer.Id,
            ProviderId = provider.Id,
            ServiceId = service.Id,
            StartUtc = baseStart.AddMinutes(30),
            EndUtc = baseStart.AddMinutes(60),
            BufferEndUtc = baseStart.AddMinutes(75),
            Status = AppointmentStatus.Confirmed,
            PaymentStatus = PaymentStatus.Unpaid,
            PriceSnapshot = 200m,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        });

        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        var pgEx = Assert.IsType<PostgresException>(ex.InnerException);
        Assert.Equal("23P01", pgEx.SqlState);
        Assert.Equal("EX_Appointments_Provider_NoOverlap", pgEx.ConstraintName);
    }

    [Fact]
    public async Task HealthEndpoint_Returns200Healthy()
    {
        await using var factory = new MawidFlowWebApplicationFactory(fixture.ConnectionString);
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task UnhandledException_InProduction_Returns500ProblemDetails_WithoutStackTrace()
    {
        await using var factory = new MawidFlowWebApplicationFactory(
            fixture.ConnectionString,
            environmentName: "Production",
            configureExtraEndpoints: app =>
                app.Map("/__test/throw", branch =>
                    branch.Run(_ => throw new InvalidOperationException("SecretBoom"))));

        using var client = factory.CreateClient();

        var response = await client.GetAsync("/__test/throw");
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.DoesNotContain("SecretBoom", body, StringComparison.Ordinal);
        Assert.DoesNotContain("StackTrace", body, StringComparison.OrdinalIgnoreCase);

        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        Assert.Equal("urn:mawidflow:problem:internal-error", root.GetProperty("type").GetString());
        Assert.Equal("internal-error", root.GetProperty("code").GetString());
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("traceId").GetString()));
    }

    [Fact]
    public async Task Startup_ThrowsInvalidOperationException_WhenBusinessSettingsTimeZoneIdIsInvalid()
    {
        await using (var db = fixture.CreateDbContext())
        {
            await db.BusinessSettings
                .Where(s => s.Id == 1)
                .ExecuteUpdateAsync(s => s.SetProperty(b => b.TimeZoneId, "Mars/Olympus"));
        }

        try
        {
            await using var factory = new MawidFlowWebApplicationFactory(fixture.ConnectionString);
            Assert.Throws<InvalidOperationException>(() => factory.CreateClient());
        }
        finally
        {
            await using var db = fixture.CreateDbContext();
            await db.BusinessSettings
                .Where(s => s.Id == 1)
                .ExecuteUpdateAsync(s => s.SetProperty(b => b.TimeZoneId, "Africa/Cairo"));
        }
    }
}
