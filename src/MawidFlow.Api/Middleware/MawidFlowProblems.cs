using System.Diagnostics;
using MawidFlow.Domain.Common;
using Microsoft.AspNetCore.Mvc;

namespace MawidFlow.Api.Middleware;

/// <summary>
/// Writes RFC 9457 <c>application/problem+json</c> responses with MawidFlow standard fields.
/// </summary>
public static class MawidFlowProblems
{
    public static Task WriteAsync(
        HttpContext ctx,
        DomainError error,
        CancellationToken cancellationToken = default) =>
        WriteAsync(ctx, error.Status, error.Code, error.Title, error.Detail, extensions: null, cancellationToken);

    public static async Task WriteAsync(
        HttpContext ctx,
        int status,
        string code,
        string title,
        string detail,
        IReadOnlyDictionary<string, object?>? extensions = null,
        CancellationToken cancellationToken = default)
    {
        var problem = new ProblemDetails
        {
            Type = $"urn:mawidflow:problem:{code}",
            Title = title,
            Status = status,
            Detail = detail,
            Instance = ctx.Request.Path
        };

        problem.Extensions["code"] = code;
        problem.Extensions["traceId"] = Activity.Current?.Id ?? ctx.TraceIdentifier;

        if (extensions is not null)
        {
            foreach (var (key, value) in extensions)
            {
                problem.Extensions[key] = value;
            }
        }

        ctx.Response.StatusCode = status;
        await ctx.Response.WriteAsJsonAsync(
            problem,
            options: null,
            contentType: "application/problem+json",
            cancellationToken: cancellationToken);
    }
}
