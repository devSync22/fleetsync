using System.Security.Claims;
using FleetSync.Application.Security;
using FleetSync.Modules.Notifications.Application;
using FleetSync.Modules.Notifications.Application.Devices;
using FleetSync.Modules.Notifications.Application.Inbox;
using FleetSync.Modules.Notifications.Application.Preferences;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace FleetSync.Modules.Notifications.Endpoints;

internal static class NotificationPolicies
{
    /// <summary>
    /// Phones and Profile switches are the mobile app's (plan §4): drivers and mechanics.
    /// shortcut: module-local until Auth adds the shared RequireDriver/RequireMechanic policies; then use those.
    /// </summary>
    public const string MobileUser = "RequireNotificationsMobileUser";

    public static readonly string[] Roles = [FleetSyncRoles.Driver, FleetSyncRoles.Mechanic];
}

/// <summary>REST routes under /api/notifications (notifications-module-plan.md §4). Every route needs a signed-in user.</summary>
internal static class NotificationEndpoints
{
    public static void MapNotificationRoutes(this RouteGroupBuilder group)
    {
        group.MapGet("/", ListAsync)
            .WithSummary("Your notifications, newest first, with the unread count for the bell")
            .WithDescription("pageSize default 20, max 100. unreadOnly = true lists only unread ones.");

        group.MapPost("/read", MarkReadAsync)
            .WithSummary("Mark notifications read")
            .WithDescription("Send 1–100 ids, or all = true. Ids that aren't yours are ignored.");

        var mobile = group.MapGroup("").RequireAuthorization(NotificationPolicies.MobileUser);

        mobile.MapPost("/devices", RegisterDeviceAsync)
            .WithSummary("Register this phone's Expo push token (after sign-in)")
            .WithDescription("201 when new; 200 when the token was already registered: it moves to you and is active again.");

        mobile.MapDelete("/devices/{id:guid}", RemoveDeviceAsync)
            .WithSummary("Remove this phone's registration (on sign-out)");

        mobile.MapGet("/preferences", GetPreferencesAsync)
            .WithSummary("Your Profile switches: trip updates and chat messages");

        mobile.MapPut("/preferences", UpdatePreferencesAsync)
            .WithSummary("Change your Profile switches")
            .WithDescription("A switched-off type is neither stored in your list nor pushed.");
    }

    private static async Task<Ok<NotificationPage>> ListAsync(
        ClaimsPrincipal user, NotificationService notifications, CancellationToken cancellationToken,
        bool unreadOnly = false, int page = 1, int pageSize = 20) =>
        TypedResults.Ok(await notifications.ListAsync(user.GetUserId(), unreadOnly, page, pageSize, cancellationToken));

    private static async Task<Results<NoContent, ProblemHttpResult>> MarkReadAsync(
        MarkNotificationsReadRequest request, ClaimsPrincipal user, NotificationService notifications, CancellationToken cancellationToken)
    {
        if (request.Validate() is { } error)
        {
            return error.ToProblem();
        }

        await notifications.MarkReadAsync(user.GetUserId(), request, cancellationToken);
        return TypedResults.NoContent();
    }

    private static async Task<Results<Created<RegisterDeviceResponse>, Ok<RegisterDeviceResponse>, ProblemHttpResult>> RegisterDeviceAsync(
        RegisterDeviceRequest request, ClaimsPrincipal user, NotificationService notifications, CancellationToken cancellationToken)
    {
        if (request.Validate() is { } error)
        {
            return error.ToProblem();
        }

        var (device, created) = await notifications.RegisterDeviceAsync(user.GetUserId(), request, cancellationToken);
        return created ? TypedResults.Created((string?)null, device) : TypedResults.Ok(device);
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> RemoveDeviceAsync(
        Guid id, ClaimsPrincipal user, NotificationService notifications, CancellationToken cancellationToken) =>
        await notifications.RemoveDeviceAsync(user.GetUserId(), id, cancellationToken)
            ? TypedResults.NoContent()
            : NotificationErrors.DeviceNotFound.ToProblem();

    private static async Task<Ok<NotificationPreferences>> GetPreferencesAsync(
        ClaimsPrincipal user, NotificationService notifications, CancellationToken cancellationToken) =>
        TypedResults.Ok(await notifications.GetPreferencesAsync(user.GetUserId(), cancellationToken));

    private static async Task<Ok<NotificationPreferences>> UpdatePreferencesAsync(
        NotificationPreferences request, ClaimsPrincipal user, NotificationService notifications, CancellationToken cancellationToken) =>
        TypedResults.Ok(await notifications.UpdatePreferencesAsync(user.GetUserId(), request, cancellationToken));
}
