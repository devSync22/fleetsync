using FleetSync.Modules.Notifications.Infrastructure.Persistence;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace FleetSync.Modules.Notifications;

/// <summary>
/// The Notifications module's public surface. The host calls <see cref="AddNotificationsModule"/> and
/// <see cref="MapNotificationsEndpoints"/>; everything else is internal. Other modules use the Contracts project.
/// </summary>
public static class NotificationsModule
{
    public const string RoutePrefix = "/api/notifications";

    public static IServiceCollection AddNotificationsModule(this IServiceCollection services, string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        services.AddDbContext<NotificationsDbContext>(options => NotificationsDbContextOptions.Configure(options, connectionString));

        services.AddHealthChecks()
            .AddDbContextCheck<NotificationsDbContext>("notifications-database", HealthStatus.Unhealthy, ["ready"]);

        return services;
    }

    public static IEndpointRouteBuilder MapNotificationsEndpoints(this IEndpointRouteBuilder endpoints) => endpoints;
}
