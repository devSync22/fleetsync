using FleetSync.Application.Drafts;
using FleetSync.Modules.Notifications.Application;
using FleetSync.Modules.Notifications.Application.Sending;
using FleetSync.Modules.Notifications.Contracts;
using FleetSync.Modules.Notifications.Endpoints;
using FleetSync.Modules.Notifications.Infrastructure.Persistence;
using FleetSync.Modules.Notifications.Infrastructure.Push;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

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

        services.TryAddSingleton(TimeProvider.System);

        services.AddAuthorizationBuilder()
            .AddPolicy(NotificationPolicies.MobileUser, policy => policy.RequireAuthenticatedUser().RequireRole(NotificationPolicies.Roles));

        // The public contract other modules call (ADR-0002).
        services.AddScoped<INotificationSender, InAppNotificationSender>();
        services.AddScoped<NotificationService>();

        // Push (plan §5): the sender queues, the worker sends. Push:Enabled = false only stops the real HTTP calls.
        services.AddOptions<PushOptions>().BindConfiguration(PushOptions.SectionName);
        services.AddSingleton<PushQueue>();
        services.AddHttpClient<IExpoPushClient, ExpoPushClient>(http => http.Timeout = TimeSpan.FromSeconds(15));
        services.AddHostedService<PushDeliveryService>();
        // One instance: the delivery worker adds tickets, the hosted loop checks their receipts ~15 minutes later.
        services.AddSingleton<PushReceiptChecker>();
        services.AddHostedService(sp => sp.GetRequiredService<PushReceiptChecker>());

        services.AddSingleton(new ActiveDraft(
            "Notifications: sample notification to yourself for seeded accounts (POST /api/notifications/dev/test)",
            "real events from Trips, Orders and Maintenance as those modules send them"));

        return services;
    }

    public static IEndpointRouteBuilder MapNotificationsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        // Any signed-in user; phones and switches add the mobile-user policy inside.
        var group = endpoints.MapGroup(RoutePrefix).WithTags("Notifications").RequireAuthorization();

        group.MapNotificationRoutes();

        // Only with Drafts:Enabled; otherwise the route doesn't exist (404).
        if (endpoints.ServiceProvider.GetRequiredService<IOptions<DraftsOptions>>().Value.Enabled)
        {
            group.MapDevEndpoints();
        }

        return endpoints;
    }
}
