using System.Text.Json;
using System.Text.Json.Serialization;
using FleetSync.Modules.Chat.Application;
using FleetSync.Modules.Chat.Application.Participants;
using FleetSync.Modules.Chat.Application.Realtime;
using FleetSync.Modules.Chat.Endpoints;
using FleetSync.Modules.Chat.Infrastructure.Participants;
using FleetSync.Modules.Chat.Infrastructure.Persistence;
using FleetSync.Modules.Orders.Contracts;
using FleetSync.Modules.Trips.Contracts;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace FleetSync.Modules.Chat;

/// <summary>
/// The Chat module's public surface. The host calls <see cref="AddChatModule"/> and <see cref="MapChatEndpoints"/>;
/// everything else is internal. Needs INotificationSender (Notifications), IOrdersForChat (Orders), ITripsForChat (Trips) and IStaffDirectory (Auth).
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

        // Rooms are read from IOrdersForChat (Orders), ITripsForChat (Trips) and IStaffDirectory (Auth); nothing is
        // stored (DI-45). RoomUpdated follows the trip events and OrderStatusChanged.
        services.AddScoped<IChatParticipantResolver, ChatParticipantResolver>();
        services.AddScoped<ChatRoomNotifier>();
        services.AddScoped<ITripEventHandler<TripAssigned>>(sp => sp.GetRequiredService<ChatRoomNotifier>());
        services.AddScoped<ITripEventHandler<TripUpdated>>(sp => sp.GetRequiredService<ChatRoomNotifier>());
        services.AddScoped<ITripEventHandler<TripStarted>>(sp => sp.GetRequiredService<ChatRoomNotifier>());
        services.AddScoped<ITripEventHandler<TripCompleted>>(sp => sp.GetRequiredService<ChatRoomNotifier>());
        services.AddScoped<ITripEventHandler<TripCancelled>>(sp => sp.GetRequiredService<ChatRoomNotifier>());
        services.AddScoped<IOrderEventHandler<OrderStatusChanged>>(sp => sp.GetRequiredService<ChatRoomNotifier>());

        services.AddScoped<ChatService>();

        AddRealtime(services);

        return services;
    }

    /// <summary>The SignalR hub (plan §5): server → client events, signed in with the same JWT as REST.</summary>
    private static void AddRealtime(IServiceCollection services)
    {
        // App-wide: SignalR's JSON settings are shared by every hub. Enums as kebab-case strings, like the REST API.
        services.AddSignalR()
            .AddJsonProtocol(json => json.PayloadSerializerOptions.Converters.Add(
                new JsonStringEnumConverter(JsonNamingPolicy.KebabCaseLower)));

        // App-wide: one IUserIdProvider for every hub. Replace, because AddSignalR registers the NameIdentifier default.
        services.Replace(ServiceDescriptor.Singleton<IUserIdProvider, SubUserIdProvider>());

        services.AddSingleton<ChatEvents>();

        // The JWT setup belongs to Auth; PostConfigure runs after it and only adds to it. Browsers can't set headers on
        // WebSockets, so the hub (and only the hub) also accepts the token from ?access_token=.
        services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, bearer =>
        {
            bearer.Events ??= new JwtBearerEvents();
            var previous = bearer.Events.OnMessageReceived;
            bearer.Events.OnMessageReceived = async context =>
            {
                await previous(context);
                if (context.Token is null && context.Request.Path.StartsWithSegments(ChatHub.Path))
                {
                    context.Token = context.Request.Query["access_token"].FirstOrDefault();
                }
            };
        });
    }

    public static IEndpointRouteBuilder MapChatEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(RoutePrefix)
            .WithTags("Chat")
            .RequireAuthorization(ChatPolicies.ChatUser);

        group.MapChatRoutes();

        // Inside the group, so the hub has the same role policy as REST. Closing at token expiry makes the client
        // reconnect with a fresh token instead of listening on an expired one.
        group.MapHub<ChatHub>(ChatHub.Path[RoutePrefix.Length..], hub => hub.CloseOnAuthenticationExpiration = true);

        return endpoints;
    }
}
