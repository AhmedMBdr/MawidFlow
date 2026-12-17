using MawidFlow.Infrastructure.Demo;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace MawidFlow.IntegrationTests.Fixtures;

public sealed class MawidFlowWebApplicationFactory(
    string connectionString,
    string environmentName = "Development",
    Action<IApplicationBuilder>? configureExtraEndpoints = null,
    IReadOnlyDictionary<string, string?>? settings = null,
    Action<IServiceCollection>? configureServices = null,
    bool enableDemoStartupSeed = false) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Bypass MvcTestingAppManifest path parsing, which breaks when the workspace path contains "'".
        builder.UseSolutionRelativeContentRoot("src/MawidFlow.Api");
        builder.UseEnvironment(environmentName);
        builder.UseSetting("ConnectionStrings:Default", connectionString);
        builder.UseSetting("Jwt:Issuer", "mawidflow");
        builder.UseSetting("Jwt:Audience", "mawidflow-staff");
        builder.UseSetting("Jwt:SigningKey", "mawidflow-integration-test-signing-key-0123456789");
        builder.UseSetting("MawidFlow:Demo:Enabled", "true");
        builder.UseSetting("RateLimiting:Enabled", "false");

        if (settings is not null)
        {
            foreach (var (key, value) in settings)
            {
                builder.UseSetting(key, value);
            }
        }

        if (configureExtraEndpoints is not null)
        {
            builder.ConfigureServices(services =>
                services.AddSingleton<IStartupFilter>(new PostPipelineStartupFilter(configureExtraEndpoints)));
        }

        if (!enableDemoStartupSeed)
        {
            builder.ConfigureServices(services =>
            {
                var descriptor = services.FirstOrDefault(
                    d => d.ServiceType == typeof(IHostedService) &&
                         d.ImplementationType == typeof(DemoSeederHostedService));
                if (descriptor is not null)
                {
                    services.Remove(descriptor);
                }
            });
        }

        if (configureServices is not null)
        {
            builder.ConfigureServices(configureServices);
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
