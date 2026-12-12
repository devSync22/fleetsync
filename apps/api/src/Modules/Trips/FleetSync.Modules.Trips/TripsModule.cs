using FleetSync.Application.Security;
using FleetSync.Modules.Trips.Application;
using FleetSync.Modules.Trips.Application.Availability;
using FleetSync.Modules.Trips.Application.CoordinatorTrips;
using FleetSync.Modules.Trips.Application.DriverTrips;
using FleetSync.Modules.Trips.Endpoints;
using FleetSync.Modules.Trips.Infrastructure.Drafts;
using FleetSync.Modules.Trips.Infrastructure.Persistence;
using FleetSync.Modules.Trips.Infrastructure.Seeding;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace FleetSync.Modules.Trips;

/// <summary>
/// The Trips module's public surface (trips-availability-plan.md). The host calls <see cref="AddTripsModule"/> and
/// <see cref="MapTripsEndpoints"/>. Everything else is internal. Needs the Fleet, Orders, Auth and Notifications
/// modules for their contracts.
/// </summary>
public static class TripsModule
{
    /// <summary>Route prefix for the trip endpoints (coordinator and driver).</summary>
    public const string RoutePrefix = "/api/trips";

    /// <summary>Route prefix for the availability schedule (coordinators only).</summary>
    public const string AvailabilityRoutePrefix = "/api/availability";

    /// <summary>Registers the module: database, trip numbers, the shared transaction, availability and the coordinator flows.</summary>
    public static IServiceCollection AddTripsModule(
        this IServiceCollection services,
        IConfiguration configuration,
        string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        services.AddOptions<TripsOptions>()
            .Bind(configuration.GetSection(TripsOptions.SectionName))
            .Validate(o => o.TurnaroundMinutes >= 0 && o.MaxTripsPerMechanic >= 1, "Trips settings are out of range.")
            .ValidateOnStart();

        services.AddDbContext<TripsDbContext>(options => TripsDbContextOptions.Configure(options, connectionString));

        // Readiness probe: /health/ready reports unhealthy if the trips tables can't be reached.
        services.AddHealthChecks()
            .AddDbContextCheck<TripsDbContext>("trips-database", HealthStatus.Unhealthy, ["ready"]);

        services.AddValidatorsFromAssembly(typeof(TripsModule).Assembly, includeInternalTypes: true);

        services.TryAddSingleton(TimeProvider.System);

        services.AddScoped<ITripNumbers, TripNumbers>();
        services.AddScoped<TripTransactions>();
        services.AddScoped<TripEventPublisher>();
        services.AddScoped<TripBookings>();
        services.AddScoped<AssignmentChecker>();
        services.AddScoped<TripNotifier>();
        services.AddScoped<TripCreationService>();
        services.AddScoped<TripQueryService>();
        services.AddScoped<TripChangeService>();
        services.AddScoped<AvailabilityDayService>();
        services.AddScoped<DriverTripQueries>();
        services.AddScoped<IDriverProfileDetails, DraftDriverProfileDetails>();
        services.AddScoped<ITripOrderDetails, DraftTripOrderDetails>();

        // Development only, and only with Trips:SeedDevelopmentData: trips for driver@fleetsync.local.
        services.AddHostedService<DevDriverTripsSeeder>();

        return services;
    }

    /// <summary>
    /// Maps the coordinator trip endpoints under <see cref="RoutePrefix"/> (coordinators only) and the driver reads
    /// under <c>/driver</c> (drivers only).
    /// </summary>
    public static IEndpointRouteBuilder MapTripsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var coordinator = endpoints.MapGroup(RoutePrefix)
            .WithTags("Trips")
            .RequireAuthorization(FleetSyncPolicies.RequireOperations);

        coordinator.MapTripCreationEndpoints();
        coordinator.MapTripManagementEndpoints();

        endpoints.MapGroup(AvailabilityRoutePrefix)
            .WithTags("Availability")
            .RequireAuthorization(FleetSyncPolicies.RequireOperations)
            .MapAvailabilityEndpoints();

        endpoints.MapGroup(RoutePrefix + "/driver")
            .WithTags("Trips (driver)")
            .RequireAuthorization(FleetSyncPolicies.RequireDriver)
            .MapDriverTripEndpoints();

        return endpoints;
    }
}
