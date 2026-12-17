using System.Text.Json;
using FluentValidation;
using MawidFlow.Api.Middleware;

namespace MawidFlow.Api.Security;

/// <summary>
/// Endpoint metadata recording the request DTO type validated by <see cref="ValidationFilter{T}"/>.
/// </summary>
public sealed record RequestValidationMetadata(Type RequestType);

/// <summary>
/// Validates the first endpoint argument of type <typeparamref name="T"/> using FluentValidation.
/// </summary>
public sealed class ValidationFilter<T> : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var validator = context.HttpContext.RequestServices.GetService<IValidator<T>>();
        if (validator is null)
        {
            return await next(context);
        }

        var argument = context.Arguments.OfType<T>().FirstOrDefault();
        if (argument is null)
        {
            await MawidFlowProblems.WriteAsync(
                context.HttpContext,
                StatusCodes.Status400BadRequest,
                "validation-failed",
                "Validation failed",
                "Request body is required.",
                cancellationToken: context.HttpContext.RequestAborted);
            return Results.Empty;
        }

        var result = await validator.ValidateAsync(argument, context.HttpContext.RequestAborted);
        if (!result.IsValid)
        {
            var errors = result.Errors
                .GroupBy(e => ToCamelCase(e.PropertyName))
                .ToDictionary(
                    g => g.Key,
                    g => g.Select(e => e.ErrorMessage).Distinct().ToArray());

            await MawidFlowProblems.WriteAsync(
                context.HttpContext,
                StatusCodes.Status400BadRequest,
                "validation-failed",
                "Validation failed",
                "One or more validation errors occurred.",
                new Dictionary<string, object?> { ["errors"] = errors },
                context.HttpContext.RequestAborted);

            return Results.Empty;
        }

        return await next(context);
    }

    private static string ToCamelCase(string propertyName)
    {
        if (string.IsNullOrEmpty(propertyName))
        {
            return string.Empty;
        }

        var segments = propertyName.Split('.');
        for (var i = 0; i < segments.Length; i++)
        {
            segments[i] = JsonNamingPolicy.CamelCase.ConvertName(segments[i]);
        }

        return string.Join('.', segments);
    }
}

public static class ValidationEndpointExtensions
{
    public static RouteHandlerBuilder WithRequestValidation<T>(this RouteHandlerBuilder builder) =>
        builder
            .AddEndpointFilter<ValidationFilter<T>>()
            .WithMetadata(new RequestValidationMetadata(typeof(T)));
}
