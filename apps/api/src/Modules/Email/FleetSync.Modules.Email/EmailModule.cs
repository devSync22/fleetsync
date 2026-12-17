using FleetSync.Application.Security;
using FleetSync.Modules.Email.Endpoints;
using FleetSync.Modules.Email.Infrastructure.Persistence;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace FleetSync.Modules.Email;

/// <summary>
/// The Email module's public surface (ADR-0002, docs/email-management-system.md). The host calls
/// <see cref="AddEmailModule"/> and <see cref="MapEmailEndpoints"/>; everything else is internal.
/// Other modules send transactional email through <c>FleetSync.Modules.Email.Contracts</c>.
/// </summary>
public static class EmailModule
{
    public const string RoutePrefix = "/api/emails";

    public static IServiceCollection AddEmailModule(this IServiceCollection services, string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        services.AddOptions<EmailOptions>().BindConfiguration(EmailOptions.SectionName);

        services.AddDbContext<EmailDbContext>(options => EmailDbContextOptions.Configure(options, connectionString));

        services.AddHealthChecks()
            .AddDbContextCheck<EmailDbContext>("email-database", HealthStatus.Unhealthy, ["ready"]);

        services.AddValidatorsFromAssembly(typeof(EmailModule).Assembly, includeInternalTypes: true);

        services.TryAddSingleton(TimeProvider.System);

        services.AddAuthorizationBuilder()
            .AddPolicy(EmailPolicies.FleetAdministrator, policy =>
                policy.RequireAuthenticatedUser().RequireRole(FleetSyncRoles.FleetAdministrator));

        return services;
    }

    public static IEndpointRouteBuilder MapEmailEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(RoutePrefix)
            .WithTags("Email")
            .RequireAuthorization(EmailPolicies.FleetAdministrator);

        group.MapEmailRoutes();

        return endpoints;
    }
}
