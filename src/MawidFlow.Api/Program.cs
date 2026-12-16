using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using MawidFlow.Api.Endpoints;
using MawidFlow.Api.HostedServices;
using MawidFlow.Api.Logging;
using MawidFlow.Api.Middleware;
using MawidFlow.Application.Common.Options;
using MawidFlow.Infrastructure;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.HttpOverrides;
using Serilog;

const int maxRequestBodyBytes = 64 * 1024;

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.ConfigureKestrel(options =>
    options.Limits.MaxRequestBodySize = maxRequestBodyBytes);

builder.Services.Configure<FormOptions>(options =>
    options.MultipartBodyLengthLimit = maxRequestBodyBytes);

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
builder.Services.AddOpenApi();

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

builder.Services.AddCors(options =>
    options.AddDefaultPolicy(policy =>
        policy.WithOrigins("http://localhost:5173")
            .AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials()));

builder.Services.AddAuthentication().AddJwtBearer();
builder.Services.AddAuthorization();
builder.Services.AddRateLimiter(_ => { });
builder.Services.AddHostedService<TimeZoneValidationHostedService>();

var app = builder.Build();

var proxySecret = builder.Configuration["Proxy:SharedSecret"];
app.UseWhen(
    context => HasValidProxySecret(context, proxySecret),
    branch => branch.UseForwardedHeaders());

app.UseSerilogRequestLogging();
app.UseExceptionHandler();

if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
}

if (app.Environment.IsDevelopment())
{
    app.UseCors();
}

app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.MapHealthEndpoints();

app.Run();

static bool HasValidProxySecret(HttpContext context, string? expectedSecret)
{
    if (string.IsNullOrEmpty(expectedSecret)
        || !context.Request.Headers.TryGetValue("X-MWF-Proxy-Secret", out var provided))
    {
        return false;
    }

    var expectedBytes = Encoding.UTF8.GetBytes(expectedSecret);
    var providedBytes = Encoding.UTF8.GetBytes(provided.ToString());
    return CryptographicOperations.FixedTimeEquals(expectedBytes, providedBytes);
}

public partial class Program;
