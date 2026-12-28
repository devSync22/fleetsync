using FleetSync.Application.Security;
using FleetSync.Modules.Reports.Application;
using FleetSync.Modules.Reports.Application.Exports;
using FleetSync.Modules.Reports.Endpoints;
using FleetSync.Modules.Reports.Infrastructure.Persistence;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace FleetSync.Modules.Reports;

/// <summary>
/// The Reports module's public surface (reports-plan.md). The host calls <see cref="AddReportsModule"/> and
/// <see cref="MapReportsEndpoints"/>. Needs the Trips, Orders, Fleet and Auth modules for their contracts.
/// </summary>
public static class ReportsModule
{
    /// <summary>Route prefix for the report endpoints.</summary>
    public const string RoutePrefix = "/api/reports";

    /// <summary>Registers the module: database, report generation and exports.</summary>
    public static IServiceCollection AddReportsModule(this IServiceCollection services, string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        services.AddDbContext<ReportsDbContext>(options => ReportsDbContextOptions.Configure(options, connectionString));

        // Readiness probe: /health/ready reports unhealthy if the reports tables can't be reached.
        services.AddHealthChecks()
            .AddDbContextCheck<ReportsDbContext>("reports-database", HealthStatus.Unhealthy, ["ready"]);

        services.AddValidatorsFromAssembly(typeof(ReportsModule).Assembly, includeInternalTypes: true);
        services.TryAddSingleton(TimeProvider.System);

        services.AddScoped<ReportService>();
        services.AddScoped<ReportExportService>();

        return services;
    }

    /// <summary>
    /// Maps the report endpoints under <see cref="RoutePrefix"/> for coordinators
    /// (<see cref="FleetSyncPolicies.RequireOperations"/>). The Fleet Owner's reports reuse them once the owner area exists.
    /// </summary>
    public static IEndpointRouteBuilder MapReportsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGroup(RoutePrefix)
            .WithTags("Reports")
            .RequireAuthorization(FleetSyncPolicies.RequireOperations)
            .MapReportEndpoints();

        return endpoints;
    }
}
