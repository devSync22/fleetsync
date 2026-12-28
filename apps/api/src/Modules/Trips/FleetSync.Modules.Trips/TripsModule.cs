using FleetSync.Application.Drafts;
using FleetSync.Application.Security;
using FleetSync.Modules.Trips.Application;
using FleetSync.Modules.Trips.Application.Availability;
using FleetSync.Modules.Trips.Application.CoordinatorTrips;
using FleetSync.Modules.Trips.Application.DriverTrips;
using FleetSync.Modules.Trips.Application.ForChat;
using FleetSync.Modules.Trips.Application.ForCustomers;
using FleetSync.Modules.Trips.Application.ForReports;
using FleetSync.Modules.Trips.Endpoints;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Hosting;
using FleetSync.Modules.Trips.Contracts;
using FleetSync.Modules.Trips.Application.ProofsOfDelivery;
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
            .Validate(o => o.TurnaroundMinutes >= 0 && o.MaxTripsPerMechanic >= 1 && o.MaxOdometerJumpKm >= 1, "Trips settings are out of range.")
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
        services.AddScoped<TripCompletionService>();
        services.AddScoped<AvailabilityDayService>();
        services.AddScoped<DriverTripQueries>();
        services.AddScoped<DriverTripSteps>();
        services.AddScoped<ProofOfDeliveryQueries>();
        services.AddScoped<ITripProofOfDelivery>(sp => sp.GetRequiredService<ProofOfDeliveryQueries>());
        // Read-only trip facts for the Reports module (Trips.Contracts).
        services.AddScoped<ITripsForReports, TripsForReports>();
        // Who is on an order's trip, for the Chat module's rooms (Trips.Contracts, DI-45).
        services.AddScoped<ITripsForChat, TripsForChat>();
        // An order's trip as the customer sees it: vehicle, driver, window, step times (Trips.Contracts).
        services.AddScoped<ITripsForCustomers, TripsForCustomers>();

        // shortcut: replace with Documents contract (Aravindi) – only DraftTripEvidenceStore. Only with Drafts:Enabled (DI-44).
        services.AddSingleton<ITripEvidenceStore>(sp =>
        {
            var drafts = sp.GetRequiredService<IOptions<DraftsOptions>>().Value;
            // An absolute Drafts:EvidencePath (a Docker volume) wins over the content root.
            var path = Path.Combine(sp.GetRequiredService<IHostEnvironment>().ContentRootPath, drafts.EvidencePath);
            return new DraftTripEvidenceStore(path, drafts.Enabled);
        });

        services.AddAuthorizationBuilder().AddPolicy(TripsPolicies.ProofOfDeliveryReader,
            policy => policy.RequireAuthenticatedUser().RequireRole(TripsPolicies.ProofOfDeliveryReaderRoles));
        services.AddScoped<IDriverProfileDetails, DraftDriverProfileDetails>();
        services.AddScoped<ITripOrderDetails, DraftTripOrderDetails>();

        // Listed in the host's startup warning when Drafts:Enabled is on.
        services.AddSingleton(new ActiveDraft(
            "Trips: sample licence number and address on seeded drivers' profiles (DraftDriverProfileDetails)",
            "driver-profile contract, Driver & Vehicle Availability KAN-301 / Auth (DI-39)"));
        services.AddSingleton(new ActiveDraft(
            "Trips: sample customer contact and place names on sample trips (DraftTripOrderDetails)",
            "Orders.Contracts lookup, trip-order integration KAN-294 (DI-40)"));
        services.AddSingleton(new ActiveDraft(
            "Trips: proof-of-delivery photos on local disk at Drafts:EvidencePath (DraftTripEvidenceStore)",
            "Documents contract, M10 (DI-44)"));
        services.AddSingleton(new ActiveDraft(
            "Trips: sample trips (ORD-SAMPLE-*) skip the Orders status move (DriverTripSteps)",
            "dev seeder using real orders, KAN-294 (DI-42)"));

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

        // The driver's steps sit beside the coordinator routes (/api/trips/{tripNumber}/start…), but for drivers only.
        endpoints.MapGroup(RoutePrefix)
            .WithTags("Trips (driver)")
            .RequireAuthorization(FleetSyncPolicies.RequireDriver)
            .MapDriverTripStepEndpoints();

        endpoints.MapGroup(RoutePrefix)
            .WithTags("Trips (driver)")
            .RequireAuthorization(FleetSyncPolicies.RequireDriver)
            .MapProofOfDeliverySubmit();

        endpoints.MapGroup(RoutePrefix)
            .WithTags("Trips (proof of delivery)")
            .RequireAuthorization(TripsPolicies.ProofOfDeliveryReader)
            .MapProofOfDeliveryReads();

        return endpoints;
    }
}
