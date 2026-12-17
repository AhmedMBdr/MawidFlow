using System.Security.Claims;
using System.Text;
using MawidFlow.Api.Middleware;
using MawidFlow.Application.Common.Options;
using MawidFlow.Application.Common.Ports;
using MawidFlow.Application.Identity;
using MawidFlow.Domain.Common;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;

namespace MawidFlow.Api.Security;

/// <summary>
/// Registers JWT bearer authentication, RBAC policies, <see cref="ICurrentUser"/>, and auth services.
/// </summary>
public static class SecurityServiceCollectionExtensions
{
    public static IServiceCollection AddMawidFlowSecurity(this IServiceCollection services)
    {
        services.AddOptions<JwtSecurityOptions>()
            .BindConfiguration(JwtSecurityOptions.SectionName)
            .Validate(
                o => !string.IsNullOrEmpty(o.SigningKey) && Encoding.UTF8.GetByteCount(o.SigningKey) >= 32,
                "Jwt:SigningKey must be at least 32 bytes.")
            .Validate(
                o => !string.IsNullOrWhiteSpace(o.Issuer) && !string.IsNullOrWhiteSpace(o.Audience),
                "Jwt:Issuer and Jwt:Audience must be configured.")
            .ValidateOnStart();

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();

        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<JwtSecurityOptions>>((options, jwtOpts) =>
            {
                var jwt = jwtOpts.Value;
                options.MapInboundClaims = false;
                options.SaveToken = false;
                options.TokenValidationParameters = JwtValidation.CreateParameters(jwt);
                options.Events = new JwtBearerEvents
                {
                    OnChallenge = ctx =>
                    {
                        ctx.HandleResponse();
                        ctx.Response.Headers.WWWAuthenticate = "Bearer";
                        return MawidFlowProblems.WriteAsync(ctx.HttpContext, AuthErrors.Unauthenticated);
                    },
                    OnForbidden = ctx =>
                        MawidFlowProblems.WriteAsync(ctx.HttpContext, DomainErrors.Forbidden()),
                };
            });

        services.AddAuthorizationBuilder()
            .AddPolicy(AuthorizationPolicies.AdminOnly, policy => policy
                .RequireAuthenticatedUser()
                .RequireRole(StaffRoles.Admin))
            .AddPolicy(AuthorizationPolicies.StaffDesk, policy => policy
                .RequireAuthenticatedUser()
                .RequireRole(StaffRoles.Admin, StaffRoles.Receptionist))
            .AddPolicy(AuthorizationPolicies.StaffAny, policy => policy
                .RequireAuthenticatedUser()
                .RequireRole(StaffRoles.Admin, StaffRoles.Receptionist, StaffRoles.Provider)
                .RequireAssertion(ctx =>
                    ctx.User.FindFirstValue(AuthClaimTypes.Role) != StaffRoles.Provider ||
                    Guid.TryParse(ctx.User.FindFirstValue(AuthClaimTypes.ProviderId), out _)));

        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUser, CurrentUser>();
        services.AddSingleton<IJwtTokenGenerator, JwtTokenGenerator>();
        services.AddSingleton(sp => sp.GetRequiredService<IOptions<MawidFlowOptions>>().Value);
        services.AddScoped<IAuthService, AuthService>();

        return services;
    }
}
