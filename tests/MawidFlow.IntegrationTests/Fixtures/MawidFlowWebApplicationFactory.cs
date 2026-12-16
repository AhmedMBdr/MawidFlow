using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace MawidFlow.IntegrationTests.Fixtures;

public sealed class MawidFlowWebApplicationFactory(
    string connectionString,
    string environmentName = "Development",
    Action<IApplicationBuilder>? configureExtraEndpoints = null) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Bypass MvcTestingAppManifest path parsing, which breaks when the workspace path contains "'".
        builder.UseSolutionRelativeContentRoot("src/MawidFlow.Api");
        builder.UseEnvironment(environmentName);
        builder.UseSetting("ConnectionStrings:Default", connectionString);

        if (configureExtraEndpoints is not null)
        {
            builder.ConfigureServices(services =>
                services.AddSingleton<IStartupFilter>(new PostPipelineStartupFilter(configureExtraEndpoints)));
        }
    }

    private sealed class PostPipelineStartupFilter(Action<IApplicationBuilder> configure) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            // Run Program.cs pipeline first so UseExceptionHandler wraps test-only endpoints.
            next(app);
            configure(app);
        };
    }
}
