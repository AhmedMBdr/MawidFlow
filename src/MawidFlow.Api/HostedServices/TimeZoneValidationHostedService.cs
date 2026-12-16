using MawidFlow.Application.Common.Ports;
using Microsoft.EntityFrameworkCore;

namespace MawidFlow.Api.HostedServices;

public sealed class TimeZoneValidationHostedService(
    IServiceScopeFactory scopeFactory,
    ITimeZoneValidator timeZoneValidator) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<IAppDbContext>();

        var timeZoneId = await dbContext.BusinessSettings
            .AsNoTracking()
            .Select(s => s.TimeZoneId)
            .FirstOrDefaultAsync(cancellationToken);

        if (timeZoneId is not null)
        {
            timeZoneValidator.ResolveOrThrow(timeZoneId);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
