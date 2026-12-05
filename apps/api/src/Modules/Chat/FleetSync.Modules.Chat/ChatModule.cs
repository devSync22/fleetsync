using FleetSync.Modules.Chat.Application;
using FleetSync.Modules.Chat.Application.Participants;
using FleetSync.Modules.Chat.Endpoints;
using FleetSync.Modules.Chat.Infrastructure.Participants;
using FleetSync.Modules.Chat.Infrastructure.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;

namespace FleetSync.Modules.Chat;

/// <summary>
/// The Chat module's public surface. The host calls <see cref="AddChatModule"/> and <see cref="MapChatEndpoints"/>;
/// everything else is internal. Needs INotificationSender from the Notifications module.
/// </summary>
public static class ChatModule
{
    public const string RoutePrefix = "/api/chat";

    public static IServiceCollection AddChatModule(this IServiceCollection services, string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        services.AddDbContext<ChatDbContext>(options => ChatDbContextOptions.Configure(options, connectionString));

        services.AddHealthChecks()
            .AddDbContextCheck<ChatDbContext>("chat-database", HealthStatus.Unhealthy, ["ready"]);

        services.AddAuthorizationBuilder()
            .AddPolicy(ChatPolicies.ChatUser, policy => policy.RequireAuthenticatedUser().RequireRole(ChatPolicies.Roles));

        services.TryAddSingleton(TimeProvider.System);

        // shortcut: in-memory orders until the Orders/Trips/Auth contracts exist; swap this registration for the real resolver.
        services.AddSingleton<InMemoryChatParticipantResolver>();
        services.AddSingleton<IChatParticipantResolver>(sp => sp.GetRequiredService<InMemoryChatParticipantResolver>());

        services.AddScoped<ChatService>();

        return services;
    }

    public static IEndpointRouteBuilder MapChatEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(RoutePrefix)
            .WithTags("Chat")
            .RequireAuthorization(ChatPolicies.ChatUser);

        group.MapChatRoutes();

        // Never mapped outside Development, so the route doesn't exist in tests or production.
        if (endpoints.ServiceProvider.GetRequiredService<IHostEnvironment>().IsDevelopment())
        {
            group.MapDevEndpoints();
        }

        return endpoints;
    }
}
