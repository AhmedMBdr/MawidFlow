using System.Globalization;
using System.Threading.RateLimiting;
using MawidFlow.Api.Middleware;
using Microsoft.AspNetCore.RateLimiting;

namespace MawidFlow.Api.Security;

/// <summary>
/// Configures the 7 rate-limit policies, 429 ProblemDetails rejection handler, and <c>RateLimiting:Enabled</c> toggle.
/// </summary>
public static class RateLimiterConfig
{
    public const string Global = "global";
    public const string Auth = "auth";
    public const string PublicBooking = "public-booking";
    public const string PublicSlots = "public-slots";
    public const string ManageLookup = "manage-lookup";
    public const string DemoReset = "demo-reset";
    public const string InternalCron = "internal-cron";

    private static readonly string[] NamedPolicies =
    [
        Auth,
        PublicBooking,
        PublicSlots,
        ManageLookup,
        DemoReset,
        InternalCron
    ];

    public static IServiceCollection AddMawidFlowRateLimiting(this IServiceCollection services)
    {
        services.AddRateLimiter(_ => { });

        services.AddOptions<RateLimiterOptions>()
            .Configure<IConfiguration>((options, cfg) =>
            {
                var enabled = cfg.GetValue("RateLimiting:Enabled", true);
                var demoEnabled = cfg.GetValue("MawidFlow:Demo:Enabled", false);

                options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
                options.OnRejected = static async (ctx, ct) =>
                {
                    var policyName = ctx.HttpContext.GetEndpoint()?
                        .Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName;
                    var fallbackSeconds = policyName == ManageLookup ? 900 : 60;

                    var retrySeconds = ctx.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter)
                        ? Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds))
                        : fallbackSeconds;

                    ctx.HttpContext.Response.Headers.RetryAfter =
                        retrySeconds.ToString(CultureInfo.InvariantCulture);

                    await MawidFlowProblems.WriteAsync(
                        ctx.HttpContext,
                        StatusCodes.Status429TooManyRequests,
                        "rate-limited",
                        "Too many requests",
                        "Rate limit exceeded. Please retry later.",
                        cancellationToken: ct);
                };

                if (!enabled)
                {
                    options.GlobalLimiter = null;
                    foreach (var policy in NamedPolicies)
                    {
                        options.AddPolicy(policy, _ => RateLimitPartition.GetNoLimiter("off"));
                    }

                    return;
                }

                options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
                    RateLimitPartition.GetFixedWindowLimiter(
                        GetClientIpKey(ctx),
                        _ => CreateFixedWindowOptions(300, TimeSpan.FromMinutes(1))));

                var demoResetCooldownSeconds = Math.Max(1, cfg.GetValue("MawidFlow:Demo:ResetCooldownSeconds", 60));

                AddIpPolicy(options, Auth, 5, TimeSpan.FromMinutes(1));
                AddIpPolicy(options, PublicBooking, demoEnabled ? 30 : 10, TimeSpan.FromMinutes(1));
                AddIpPolicy(options, PublicSlots, 120, TimeSpan.FromMinutes(1));
                AddIpPolicy(options, ManageLookup, 5, TimeSpan.FromMinutes(15));
                options.AddPolicy(DemoReset, _ =>
                    RateLimitPartition.GetFixedWindowLimiter(
                        DemoReset,
                        _ => CreateFixedWindowOptions(1, TimeSpan.FromSeconds(demoResetCooldownSeconds))));
                AddIpPolicy(options, InternalCron, 10, TimeSpan.FromMinutes(1));
            });

        return services;
    }

    private static string GetClientIpKey(HttpContext ctx) =>
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    private static FixedWindowRateLimiterOptions CreateFixedWindowOptions(
        int permitLimit,
        TimeSpan window) =>
        new()
        {
            PermitLimit = permitLimit,
            Window = window,
            QueueLimit = 0,
            AutoReplenishment = true
        };

    private static void AddIpPolicy(
        RateLimiterOptions options,
        string name,
        int permitLimit,
        TimeSpan window) =>
        options.AddPolicy(name, ctx =>
            RateLimitPartition.GetFixedWindowLimiter(
                GetClientIpKey(ctx),
                _ => CreateFixedWindowOptions(permitLimit, window)));
}
