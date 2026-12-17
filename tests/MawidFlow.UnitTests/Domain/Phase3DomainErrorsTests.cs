using System.Text.Json;
using MawidFlow.Api.Middleware;
using MawidFlow.Domain.Common;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace MawidFlow.UnitTests.Domain;

public sealed class Phase3DomainErrorsTests
{
    [Fact]
    public void DomainError_FourArgConstruction_SetsExtensionsToNull()
    {
        var error = new DomainError("custom-code", "Custom Title", 400, "Custom detail");

        Assert.Equal("custom-code", error.Code);
        Assert.Equal("Custom Title", error.Title);
        Assert.Equal(400, error.Status);
        Assert.Equal("Custom detail", error.Detail);
        Assert.Null(error.Extensions);
    }

    [Fact]
    public void BlockOverlapsAppointments_Produces409WithConflictsExtension()
    {
        var conflicts = new List<AppointmentConflict>
        {
            new(Guid.NewGuid(), "MWF-2026-0001", new DateTime(2026, 12, 20, 9, 0, 0, DateTimeKind.Utc))
        };

        var error = DomainErrors.BlockOverlapsAppointments(conflicts);

        Assert.Equal(409, error.Status);
        Assert.Equal("block-overlaps-appointments", error.Code);
        Assert.NotNull(error.Extensions);
        Assert.Same(conflicts, error.Extensions["conflicts"]);
    }

    [Fact]
    public void ProviderHasFutureAppointments_Produces409WithConflictsExtension()
    {
        var conflicts = new List<AppointmentConflict>
        {
            new(Guid.NewGuid(), "MWF-2026-0002", new DateTime(2026, 12, 21, 10, 30, 0, DateTimeKind.Utc))
        };

        var error = DomainErrors.ProviderHasFutureAppointments(conflicts);

        Assert.Equal(409, error.Status);
        Assert.Equal("provider-has-future-appointments", error.Code);
        Assert.NotNull(error.Extensions);
        Assert.Same(conflicts, error.Extensions["conflicts"]);
    }

    [Fact]
    public void LastAdmin_Produces409WithLastAdminCode()
    {
        var error = DomainErrors.LastAdmin();

        Assert.Equal(409, error.Status);
        Assert.Equal("last-admin", error.Code);
    }

    [Fact]
    public void ProviderUserLinked_Produces409WithProviderUserLinkedCode()
    {
        var error = DomainErrors.ProviderUserLinked();

        Assert.Equal(409, error.Status);
        Assert.Equal("provider-user-linked", error.Code);
    }

    [Fact]
    public void ProviderServiceMismatch_Produces422WithProviderServiceMismatchCode()
    {
        var error = DomainErrors.ProviderServiceMismatch();

        Assert.Equal(422, error.Status);
        Assert.Equal("provider-service-mismatch", error.Code);
    }

    [Fact]
    public void ProviderRoleRequired_Produces422WithProviderRoleRequiredCode()
    {
        var error = DomainErrors.ProviderRoleRequired();

        Assert.Equal(422, error.Status);
        Assert.Equal("provider-role-required", error.Code);
    }

    [Fact]
    public void ValidationFailed_WithErrorsDictionary_Produces400WithErrorsExtension()
    {
        var errors = new Dictionary<string, string[]>
        {
            ["email"] = ["REQUIRED"]
        };

        var error = DomainErrors.ValidationFailed(errors);

        Assert.Equal(400, error.Status);
        Assert.Equal("validation-failed", error.Code);
        Assert.NotNull(error.Extensions);
        Assert.Same(errors, error.Extensions["errors"]);
    }

    [Fact]
    public async Task MawidFlowProblems_WriteAsync_ForwardsDomainErrorExtensionsAsCamelCaseProblemJson()
    {
        var appointmentId = Guid.Parse("01947000-0000-7000-8000-000000000001");
        var startUtc = new DateTime(2026, 12, 22, 14, 0, 0, DateTimeKind.Utc);
        var conflicts = new List<AppointmentConflict>
        {
            new(appointmentId, "MWF-2026-0042", startUtc)
        };
        var error = DomainErrors.BlockOverlapsAppointments(conflicts);

        var ctx = new DefaultHttpContext();
        ctx.Request.Path = "/api/admin/blocked-slots";
        using var body = new MemoryStream();
        ctx.Response.Body = body;

        await MawidFlowProblems.WriteAsync(ctx, error);

        Assert.Equal(409, ctx.Response.StatusCode);
        Assert.StartsWith("application/problem+json", ctx.Response.ContentType, StringComparison.OrdinalIgnoreCase);

        body.Position = 0;
        using var doc = await JsonDocument.ParseAsync(body);
        var root = doc.RootElement;

        Assert.Equal("urn:mawidflow:problem:block-overlaps-appointments", root.GetProperty("type").GetString());
        Assert.Equal("block-overlaps-appointments", root.GetProperty("code").GetString());
        Assert.Equal(409, root.GetProperty("status").GetInt32());

        var conflictsJson = root.GetProperty("conflicts");
        Assert.Equal(JsonValueKind.Array, conflictsJson.ValueKind);
        Assert.Single(conflictsJson.EnumerateArray());

        var first = conflictsJson[0];
        Assert.Equal(appointmentId.ToString(), first.GetProperty("appointmentId").GetString());
        Assert.Equal("MWF-2026-0042", first.GetProperty("referenceCode").GetString());
        Assert.Equal("2026-12-22T14:00:00Z", first.GetProperty("startUtc").GetString());
    }
}
