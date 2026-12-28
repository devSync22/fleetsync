using System.Security.Claims;
using FleetSync.Application.Drafts;
using FleetSync.Modules.Notifications.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace FleetSync.Modules.Notifications.Endpoints;

/// <summary>
/// Body of POST /api/notifications/dev/test. Type defaults to trip-assigned. OrderNumber: a chat room you are in, so a
/// chat-message sample opens it when tapped.
/// </summary>
internal sealed record DevTestNotificationRequest(NotificationType? Type, string? OrderNumber);

/// <summary>
/// Draft (mapped only with Drafts:Enabled): sends a sample notification to the signed-in seeded account (…@fleetsync.local)
/// through <see cref="INotificationSender"/>, so the inbox can be tried. Real accounts get 403.
/// </summary>
internal static class DevEndpoints
{
    public static void MapDevEndpoints(this RouteGroupBuilder group) =>
        group.MapPost("/dev/test", SendTestAsync)
            .WithSummary("Draft: send a sample notification to your seeded test account")
            .WithDescription("Goes through INotificationSender, so your Profile switches apply: a switched-off type is not stored. " +
                             "Also pushed to your registered phones when Push:Enabled is true. For chat-message, pass the orderNumber " +
                             "of a chat room you are in so the tap opens it; without it the tap opens nothing.");

    private static async Task<Results<NoContent, ForbidHttpResult>> SendTestAsync(
        DevTestNotificationRequest? request,
        ClaimsPrincipal user,
        INotificationSender sender,
        CancellationToken cancellationToken)
    {
        if (!DraftsOptions.IsSampleAccount(user.FindFirstValue("email")))
        {
            return TypedResults.Forbid();
        }

        var type = request?.Type ?? NotificationType.TripAssigned;
        var (title, body, data) = Sample(type, request?.OrderNumber);

        await sender.SendAsync(
            new NotificationRequest([user.GetUserId()], type, title, body, data, NotificationChannels.InApp | NotificationChannels.Push),
            cancellationToken);

        return TypedResults.NoContent();
    }

    private static (string Title, string Body, NotificationData Data) Sample(NotificationType type, string? orderNumber) => type switch
    {
        NotificationType.TripAssigned => (
            "New trip assigned · TRP-2208",
            "Colombo Pharma → City Hospital store, Negombo. Pickup 09:30 with WP LB-7702. Tap to open the trip.",
            new NotificationData(TripId: Guid.NewGuid(), TripNumber: "TRP-2208", OrderNumber: "ORD-1053")),
        NotificationType.ChatMessage => (
            "New message from Coordinator",
            "Please call me when you reach the warehouse.",
            // Rooms are real orders only (KAN-342), and Notifications can't look one up, so the caller names it.
            new NotificationData(OrderNumber: orderNumber)),
        _ => ($"Test notification ({type})", "Sent from the draft test endpoint.", new NotificationData()),
    };
}
