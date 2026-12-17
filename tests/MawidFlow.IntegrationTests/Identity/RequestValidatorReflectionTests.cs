using FluentValidation;
using MawidFlow.Api.Security;
using MawidFlow.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MawidFlow.IntegrationTests.Identity;

[Trait("Category", "AuthAndSecurity")]
public sealed class RequestValidatorReflectionTests(PostgresTestFixture fixture)
    : IClassFixture<PostgresTestFixture>
{
    [Fact]
    public async Task EveryBodyEndpoint_HasValidationFilter_AndRegisteredValidator()
    {
        await using var factory = new MawidFlowWebApplicationFactory(fixture.ConnectionString);
        var dataSource = factory.Services.GetRequiredService<EndpointDataSource>();
        await using var scope = factory.Services.CreateAsyncScope();

        var checkedCount = 0;

        foreach (var endpoint in dataSource.Endpoints)
        {
            var accepts = endpoint.Metadata.GetMetadata<IAcceptsMetadata>();
            if (accepts?.RequestType is null)
            {
                continue;
            }

            checkedCount++;

            var validationMeta = endpoint.Metadata.GetMetadata<RequestValidationMetadata>();
            Assert.NotNull(validationMeta);
            Assert.Equal(accepts.RequestType, validationMeta.RequestType);

            var validatorType = typeof(IValidator<>).MakeGenericType(accepts.RequestType);
            var validator = scope.ServiceProvider.GetService(validatorType);
            Assert.NotNull(validator);
        }

        Assert.True(checkedCount >= 1, $"Expected at least 1 body endpoint, but found {checkedCount}.");
    }
}
