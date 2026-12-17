using System.Text.Json.Serialization;
using FluentValidation;
using MawidFlow.Api.Appointments;
using MawidFlow.Api.Booking;
using MawidFlow.Api.Catalog;
using MawidFlow.Api.Customers;
using MawidFlow.Api.Demo;
using MawidFlow.Api.Endpoints;
using MawidFlow.Api.HostedServices;
using MawidFlow.Api.Identity;
using MawidFlow.Api.Logging;
using MawidFlow.Api.Middleware;
using MawidFlow.Api.Notifications;
using MawidFlow.Api.Scheduling;
using MawidFlow.Api.Security;
using MawidFlow.Api.Settings;
using MawidFlow.Application;
using MawidFlow.Application.Common.Options;
using MawidFlow.Domain.Common;
using MawidFlow.Infrastructure;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;
using Serilog;

const int maxRequestBodyBytes = RequestBodyLimitMiddleware.MaxRequestBodyBytes;

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.ConfigureKestrel(options =>
    options.Limits.MaxRequestBodySize = maxRequestBodyBytes);

builder.Services.Configure<FormOptions>(options =>
    options.MultipartBodyLengthLimit = maxRequestBodyBytes);

builder.Services.Configure<IISServerOptions>(options =>
    options.MaxRequestBodySize = maxRequestBodyBytes);

builder.Services.Configure<RouteHandlerOptions>(options =>
    options.ThrowOnBadRequest = true);

builder.Host.UseSerilog((context, services, configuration) =>
    configuration
        .ReadFrom.Configuration(context.Configuration)
        .ReadFrom.Services(services)
        .Destructure.With<PiiMaskingDestructuringPolicy>()
        .Enrich.With<PiiMaskingEnricher>()
        .Enrich.FromLogContext());

builder.Services.Configure<MawidFlowOptions>(
    builder.Configuration.GetSection(MawidFlowOptions.SectionName));

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddInfrastructure(builder.Configuration);

builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddValidatorsFromAssemblyContaining<ApplicationAssemblyMarker>();
builder.Services.AddOpenApi("v1", options =>
{
    options.AddDocumentTransformer((document, _, _) =>
    {
        document.Info.Title = "MawidFlow API";
        document.Info.Version = "v1";
        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        document.Components.SecuritySchemes["Bearer"] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT",
            Description = "JWT Bearer authentication"
        };
        return Task.CompletedTask;
    });
});

builder.Services.AddMawidFlowProxyTrust();

builder.Services.AddCors(options =>
    options.AddDefaultPolicy(policy =>
        policy.WithOrigins("http://localhost:5173")
            .AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials()));

builder.Services.AddMawidFlowSecurity();
builder.Services.AddMawidFlowRateLimiting();
builder.Services.AddHostedService<TimeZoneValidationHostedService>();

var app = builder.Build();

app.UseTrustedProxyForwardedHeaders();

app.UseSerilogRequestLogging();
app.UseExceptionHandler();
app.UseMiddleware<RequestBodyLimitMiddleware>();

if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
}

if (app.Environment.IsDevelopment())
{
    app.UseCors();
}

app.UseRouting();
app.Use((ctx, next) =>
{
    if (ctx.GetEndpoint()?.Metadata.GetMetadata<DemoEndpointMetadata>() is not null &&
        !ctx.RequestServices.GetRequiredService<MawidFlowOptions>().Demo.Enabled)
    {
        throw new DomainException(DomainErrors.NotFound("Demo mode is disabled."));
    }

    return next(ctx);
});
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

var demoEnabled = app.Services.GetRequiredService<IOptions<MawidFlowOptions>>().Value.Demo.Enabled;
if (app.Environment.IsDevelopment() || demoEnabled)
{
    app.MapOpenApi();
}

app.MapHealthEndpoints();
app.MapAuthEndpoints();
app.MapUserEndpoints();
app.MapSettingsEndpoints();
app.MapServiceEndpoints();
app.MapProviderEndpoints();
app.MapWorkingHoursEndpoints();
app.MapBlockedSlotEndpoints();
app.MapPublicSlotEndpoints();
app.MapPublicBookingEndpoints();
app.MapNotificationEndpoints();
app.MapStaffAppointmentEndpoints();
app.MapCustomerEndpoints();
app.MapDemoEndpoints();

AdminEndpointPolicyGuard.EnsureCompliant(app);

app.Run();

public partial class Program;
