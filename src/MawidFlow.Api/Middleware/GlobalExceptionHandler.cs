using System.Globalization;
using MawidFlow.Domain.Common;
using Microsoft.AspNetCore.Diagnostics;

namespace MawidFlow.Api.Middleware;

public sealed class GlobalExceptionHandler(
    IHostEnvironment environment,
    ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        if (exception is DomainException domainException)
        {
            logger.LogInformation(
                "Domain exception ({Code}) on {Method} {Path}: {Detail}",
                domainException.Error.Code,
                httpContext.Request.Method,
                httpContext.Request.Path,
                domainException.Error.Detail);

            if (exception is RateLimitedException rateLimited)
            {
                httpContext.Response.Headers.RetryAfter =
                    rateLimited.RetryAfterSeconds.ToString(CultureInfo.InvariantCulture);
            }

            await MawidFlowProblems.WriteAsync(httpContext, domainException.Error, cancellationToken);
            return true;
        }

        var (statusCode, code, title) = exception switch
        {
            BadHttpRequestException { StatusCode: StatusCodes.Status413PayloadTooLarge } =>
                (StatusCodes.Status413PayloadTooLarge, "payload-too-large", "Request payload exceeds the 64 KB limit."),
            BadHttpRequestException =>
                (StatusCodes.Status400BadRequest, "validation-failed", "The request could not be parsed."),
            _ =>
                (StatusCodes.Status500InternalServerError, "internal-error", "An unexpected error occurred.")
        };

        if (statusCode >= StatusCodes.Status500InternalServerError)
        {
            logger.LogError(
                exception,
                "Unhandled exception on {Method} {Path}",
                httpContext.Request.Method,
                httpContext.Request.Path);
        }
        else
        {
            logger.LogWarning(
                exception,
                "Rejected HTTP request ({StatusCode}) on {Method} {Path}",
                statusCode,
                httpContext.Request.Method,
                httpContext.Request.Path);
        }

        var detail = environment.IsDevelopment() ? exception.Message : title;
        await MawidFlowProblems.WriteAsync(
            httpContext,
            statusCode,
            code,
            title,
            detail,
            cancellationToken: cancellationToken);

        return true;
    }
}
