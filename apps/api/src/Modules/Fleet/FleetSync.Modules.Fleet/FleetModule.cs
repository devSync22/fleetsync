using FleetSync.Application.Security;
using FleetSync.Modules.Fleet.Application;
using FleetSync.Modules.Fleet.Contracts;
using FleetSync.Modules.Fleet.Endpoints;
using FleetSync.Modules.Fleet.Infrastructure.Persistence;
using FleetSync.Modules.Fleet.Infrastructure.Seeding;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace FleetSync.Modules.Fleet;

/// <summary>
/// The Fleet module's public surface. The host calls <see cref="AddFleetModule"/> and <see cref="MapFleetEndpoints"/>;
/// other modules use <see cref="IVehicleDirectory"/> and <see cref="IOdometerRecorder"/>. Everything else is internal.
/// </summary>
public static class FleetModule
{
    /// <summary>Route prefix for the Fleet endpoints.</summary>
    public const string RoutePrefix = "/api/fleet";

    /// <summary>Registers the module: database, contract implementations and the development seed data.</summary>
    public static IServiceCollection AddFleetModule(
        this IServiceCollection services,
        IConfiguration configuration,
        string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        services.AddOptions<FleetOptions>().Bind(configuration.GetSection(FleetOptions.SectionName));

        services.AddDbContext<FleetDbContext>(options => FleetDbContextOptions.Configure(options, connectionString));

        // Readiness probe: /health/ready reports unhealthy if the fleet tables can't be reached.
        services.AddHealthChecks()
            .AddDbContextCheck<FleetDbContext>("fleet-database", HealthStatus.Unhealthy, ["ready"]);

        services.TryAddSingleton(TimeProvider.System);

        // The public contract (Fleet.Contracts).
        services.AddScoped<IVehicleDirectory, VehicleDirectory>();
        services.AddScoped<IOdometerRecorder, OdometerRecorder>();

        // The Fleet Administrator's Manage Vehicles (KAN-233).
        services.AddScoped<VehicleAdministration>();

        services.AddHostedService<DevVehiclesSeeder>();

        return services;
    }

    /// <summary>
    /// Maps the Fleet endpoints under <see cref="RoutePrefix"/>: the coordinator's read-only vehicle list
    /// (<see cref="FleetSyncPolicies.RequireOperations"/>) and, under <c>/admin</c>, the Fleet Administrator's Manage
    /// Vehicles (<see cref="FleetSyncPolicies.RequireFleetAdministrator"/>). Separate groups, because policies on a
    /// group and a nested group would both have to pass.
    /// </summary>
    public static IEndpointRouteBuilder MapFleetEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(RoutePrefix)
            .WithTags("Fleet")
            .RequireAuthorization(FleetSyncPolicies.RequireOperations);

        group.MapVehicleEndpoints();

        var admin = endpoints.MapGroup($"{RoutePrefix}/admin")
            .WithTags("Fleet")
            .RequireAuthorization(FleetSyncPolicies.RequireFleetAdministrator);

        admin.MapAdminVehicleEndpoints();

        return endpoints;
    }
}
