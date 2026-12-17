using MawidFlow.Application.Common.Options;
using MawidFlow.Domain.Common;

namespace MawidFlow.Api.Demo;

/// <summary>
/// Endpoint metadata marker identifying demo-only routes gated by <c>MawidFlow:Demo:Enabled</c>.
/// </summary>
public sealed class DemoEndpointMetadata;

/// <summary>
/// Rejects requests to demo endpoints with <c>404 not-found</c> when <c>MawidFlow:Demo:Enabled</c> is false.
/// </summary>
public sealed class DemoEnabledEndpointFilter : IEndpointFilter
{
    public ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var options = context.HttpContext.RequestServices.GetRequiredService<MawidFlowOptions>();
        if (!options.Demo.Enabled)
        {
            throw new DomainException(DomainErrors.NotFound("Demo mode is disabled."));
        }

        return next(context);
    }
}
