
using System.Text.Json;
using System.Text.Json.Serialization;
using FleetSync.Api.OpenApi;
using FleetSync.Api.Security;
using FleetSync.Application.Drafts;
using FleetSync.Infrastructure;
using FleetSync.Infrastructure.Persistence;
using FleetSync.Modules.Auth;
using FleetSync.Modules.Chat;
using FleetSync.Modules.Email;
using FleetSync.Modules.Fleet;
using FleetSync.Modules.Notifications;
using FleetSync.Modules.Orders;
using FleetSync.Modules.Payments;
using FleetSync.Modules.Reports;
using FleetSync.Modules.Trips;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

// OpenAPI: the document is generated from the endpoints by the built-in
// Microsoft.AspNetCore.OpenApi; FleetSyncOpenApi adds the title and JWT scheme.
builder.Services.AddOpenApi(FleetSyncOpenApi.Configure);

// Read the database connection string
var connectionString =
    builder.Configuration.GetConnectionString(
        "FleetSyncDatabase");

if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException(
        "Database connection string is missing. " +
        "Configure ConnectionStrings:FleetSyncDatabase.");
}

// Register EF Core and PostgreSQL
builder.Services.AddInfrastructure(connectionString);

// Drafts: stand-ins for other modules' missing contracts, read by Trips, Chat and Notifications.
// Off unless Drafts:Enabled is true (appsettings.Development.json, or Drafts__Enabled on a demo host).
builder.Services.AddOptions<DraftsOptions>().BindConfiguration(DraftsOptions.SectionName);

// Modules (modular monolith): each module registers its own
// database context, services and endpoints.
builder.Services.AddAuthModule(builder.Configuration, connectionString);
builder.Services.AddNotificationsModule(connectionString);
builder.Services.AddChatModule(connectionString);
builder.Services.AddEmailModule(connectionString);
builder.Services.AddOrdersModule(builder.Configuration, connectionString);
builder.Services.AddFleetModule(builder.Configuration, connectionString);
builder.Services.AddTripsModule(builder.Configuration, connectionString);
builder.Services.AddReportsModule(connectionString);
builder.Services.AddPaymentsModule(builder.Configuration, connectionString);

// Deny by default: any endpoint that doesn't declare a policy or
// AllowAnonymous() requires a signed-in user, so a forgotten
// RequireAuthorization() in a new module never leaves data public.
// The shared policies (RequireOperations, …) are registered here once for every module.
builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build())
    .AddFleetSyncPolicies();

// Errors are returned as RFC 9457 ProblemDetails with a trace id,
// so clients can show a message and support can find the log entry.
builder.Services.AddProblemDetails(options =>
    options.CustomizeProblemDetails = context =>
        context.ProblemDetails.Extensions.TryAdd(
            "traceId",
            context.HttpContext.TraceIdentifier));

// JSON conventions for the whole API: enums as kebab-case strings
// ("driver", "light-lorry"), matching the web and mobile types.
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(
        new JsonStringEnumConverter(JsonNamingPolicy.KebabCaseLower)));

// CORS: only the configured frontends may call the API from a browser.
// AllowCredentials lets the web app send the HttpOnly refresh cookie.
var allowedOrigins =
    builder.Configuration
        .GetSection("Cors:AllowedOrigins")
        .Get<string[]>() ?? [];

builder.Services.AddCors(options =>
    options.AddDefaultPolicy(policy =>
        policy.WithOrigins(allowedOrigins)
            .AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials()));

// Behind Caddy every request comes from Caddy's address over plain HTTP. Read the client's IP and scheme from
// X-Forwarded-For / X-Forwarded-Proto so rate limits, the audit trail and Request.IsHttps see the real values.
// Trusted senders: loopback (the default) plus private networks, which covers the Docker network Caddy uses.
// Only one hop is read, and Caddy overwrites any X-Forwarded-For a client sends, so it can't be spoofed through Caddy.
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse("10.0.0.0/8"));
    options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse("172.16.0.0/12"));
    options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse("192.168.0.0/16"));
});

// Register health checks
builder.Services
    .AddHealthChecks()
    .AddDbContextCheck<FleetSyncDbContext>(
        name: "postgresql",
        failureStatus: HealthStatus.Unhealthy,
        tags: new[] { "ready" });

var app = builder.Build();

// First in the pipeline, so everything after it sees the client's IP and scheme.
app.UseForwardedHeaders();

// One warning per start, so nobody mistakes a demo running on drafts for the finished system.
if (app.Services.GetRequiredService<IOptions<DraftsOptions>>().Value.Enabled)
{
    app.Logger.LogWarning(
        "Drafts:Enabled is on: sample data (seeded accounts only) and stand-in storage are active. {Drafts}",
        string.Join(" | ", app.Services.GetServices<ActiveDraft>().Select(d => $"{d.Name} → {d.ReplacedBy}")));
}

// Unhandled exceptions and bare error status codes become ProblemDetails.
app.UseExceptionHandler();
app.UseStatusCodePages();

// Development only: the raw OpenAPI document (/openapi/v1.json) and the
// interactive API reference rendered from it by Scalar (/scalar).
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi().AllowAnonymous();
    app.MapScalarApiReference(options => options
            .WithTitle("FleetSync API")
            .AddPreferredSecuritySchemes("Bearer"))
        .AllowAnonymous();
}

app.UseCors();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

// Health probes are anonymous: load balancers and uptime checks call them without a token.

// Keep the original endpoint as a liveness check
app.MapHealthChecks("/health", new HealthCheckOptions
{
    Predicate = _ => false
}).AllowAnonymous();

// Explicit liveness endpoint
app.MapHealthChecks("/health/live", new HealthCheckOptions
{
    Predicate = _ => false
}).AllowAnonymous();

// PostgreSQL readiness endpoint
app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("ready")
}).AllowAnonymous();

// Module endpoints
app.MapAuthEndpoints();
app.MapNotificationsEndpoints();
app.MapChatEndpoints();
app.MapEmailEndpoints();
app.MapOrdersEndpoints();
app.MapFleetEndpoints();
app.MapTripsEndpoints();
app.MapReportsEndpoints();
app.MapPaymentsEndpoints();

app.Run();

/// <summary>
/// Exposes the generated Program class so integration tests can
/// start the API in memory with WebApplicationFactory.
/// </summary>
public partial class Program;
