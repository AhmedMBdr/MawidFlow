using MawidFlow.Application.Common.Options;
using MawidFlow.Application.Demo;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace MawidFlow.Infrastructure.Demo;

public sealed class DemoSeederHostedService(
    IServiceScopeFactory scopeFactory,
    IOptions<MawidFlowOptions> options) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (!options.Value.Demo.Enabled)
        {
            return;
        }

        await using var scope = scopeFactory.CreateAsyncScope();
        var seeder = scope.ServiceProvider.GetRequiredService<IDemoSeeder>();
        await seeder.SeedIfEmptyAsync(cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
