using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.HttpOverrides;

namespace MawidFlow.Api.Security;

/// <summary>
/// Validates the Cloudflare proxy shared secret before trusting forwarded headers and strips the secret header.
/// </summary>
public static class ProxyTrust
{
    public const string SecretHeaderName = "X-MWF-Proxy-Secret";
    private const string TrustedProxyItemKey = "__MawidFlow_TrustedProxy";

    public static bool HasValidSecret(HttpContext ctx, string? expected)
    {
        if (string.IsNullOrEmpty(expected)
            || !ctx.Request.Headers.TryGetValue(SecretHeaderName, out var provided))
        {
            return false;
        }

        var expectedBytes = Encoding.UTF8.GetBytes(expected);
        var providedBytes = Encoding.UTF8.GetBytes(provided.ToString());
        return CryptographicOperations.FixedTimeEquals(expectedBytes, providedBytes);
    }

    public static IServiceCollection AddMawidFlowProxyTrust(this IServiceCollection services)
    {
        services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            options.KnownIPNetworks.Clear();
            options.KnownProxies.Clear();
        });

        return services;
    }

    public static WebApplication UseTrustedProxyForwardedHeaders(this WebApplication app)
    {
        app.Use(async (ctx, next) =>
        {
            var expected = ctx.RequestServices.GetRequiredService<IConfiguration>()["Proxy:SharedSecret"];
            var isValid = HasValidSecret(ctx, expected);
            ctx.Request.Headers.Remove(SecretHeaderName);

            if (isValid)
            {
                ctx.Items[TrustedProxyItemKey] = true;
            }

            await next(ctx);
        });

        app.UseWhen(
            ctx => ctx.Items.ContainsKey(TrustedProxyItemKey),
            branch => branch.UseForwardedHeaders());

        return app;
    }
}
