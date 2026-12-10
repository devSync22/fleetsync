using FleetSync.Modules.Trips.Application;
using FleetSync.Modules.Trips.Infrastructure.Persistence;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace FleetSync.Modules.Trips;

/// <summary>
/// The Trips module's public surface (trips-availability-plan.md). The host calls <see cref="AddTripsModule"/>;
/// the coordinator endpoints (<c>MapTripsEndpoints</c>) come with slice 2. Everything else is internal.
/// </summary>
public static class TripsModule
{
    /// <summary>Route prefix for the trip endpoints (coordinator and driver).</summary>
    public const string RoutePrefix = "/api/trips";

    /// <summary>Registers the module: database, trip numbers, the shared transaction and the event publisher.</summary>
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

        services.TryAddSingleton(TimeProvider.System);

        services.AddScoped<ITripNumbers, TripNumbers>();
        services.AddScoped<TripTransactions>();
        services.AddScoped<TripEventPublisher>();

        return services;
    }
}
