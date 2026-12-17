using MawidFlow.Api.Middleware;
using Microsoft.AspNetCore.Http.Features;

namespace MawidFlow.Api.Security;

/// <summary>
/// Enforces the 64 KB request body cap across Kestrel, IIS in-process, and TestServer.
/// </summary>
public sealed class RequestBodyLimitMiddleware(RequestDelegate next)
{
    public const int MaxRequestBodyBytes = 64 * 1024;

    public async Task InvokeAsync(HttpContext context)
    {
        var maxBodySizeFeature = context.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (maxBodySizeFeature is { IsReadOnly: false })
        {
            maxBodySizeFeature.MaxRequestBodySize = MaxRequestBodyBytes;
        }

        if (context.Request.ContentLength > MaxRequestBodyBytes)
        {
            await MawidFlowProblems.WriteAsync(
                context,
                StatusCodes.Status413PayloadTooLarge,
                "payload-too-large",
                "Request payload exceeds the 64 KB limit.",
                "Request payload exceeds the 64 KB limit.",
                cancellationToken: context.RequestAborted);
            return;
        }

        await next(context);
    }
}
