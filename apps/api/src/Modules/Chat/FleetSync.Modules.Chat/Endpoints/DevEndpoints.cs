using System.Security.Claims;
using FleetSync.Application.Drafts;
using FleetSync.Modules.Chat.Application.Participants;
using FleetSync.Modules.Chat.Domain;
using FleetSync.Modules.Chat.Infrastructure.Participants;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace FleetSync.Modules.Chat.Endpoints;

/// <summary>
/// Draft (mapped only with Drafts:Enabled): puts the signed-in seeded account (…@fleetsync.local) on three sample orders, so
/// chat can be tried before the Orders and Trips modules exist. Chat can't read Auth's tables (ADR-0002), so each account
/// joins itself. Real accounts get 403: sample rooms are never shown to real users.
/// </summary>
internal static class DevEndpoints
{
    private sealed record Sample(ChatOrder Order, ChatRole[] Roles);

    // Fixed ids: messages sent before an API restart still belong to the same order after joining again.
    private static readonly Sample[] Samples =
    [
        new(Order("0193f000-0000-7000-8000-000000001001", "ORD-DEV-1001", "TRP-DEV-2001", "in-progress", "in-progress"),
            [ChatRole.Coordinator, ChatRole.Customer, ChatRole.Driver, ChatRole.Mechanic]),
        new(Order("0193f000-0000-7000-8000-000000001002", "ORD-DEV-1002", "TRP-DEV-2002", "completed", "completed"),
            [ChatRole.Coordinator, ChatRole.Customer, ChatRole.Driver, ChatRole.Mechanic]),
        // Not reviewed yet: only the customer is on it, so sending returns chat.no_coordinator.
        new(Order("0193f000-0000-7000-8000-000000001003", "ORD-DEV-1003", null, "pending-review", null),
            [ChatRole.Customer]),
    ];

    public static void MapDevEndpoints(this RouteGroupBuilder group)
    {
        group.MapPost("/dev/join", JoinAsync)
            .WithSummary("Draft: put your seeded test account on the sample chat orders")
            .WithDescription("ORD-DEV-1001 (open, all roles), ORD-DEV-1002 (completed, read-only), ORD-DEV-1003 (no coordinator, customer only). "
                             + "Call once per account after each API restart. Joining replaces an earlier account with the same role.");

        group.MapPost("/dev/rooms/{orderNumber}/status", SetStatusAsync)
            .WithSummary("Draft: change a sample room's order and trip status")
            .WithDescription("Stands in for the Orders/Trips status change, so RoomUpdated and read-only rooms can be tried. "
                             + "Example: { \"orderStatus\": \"completed\", \"tripStatus\": \"completed\" } closes the room.");
    }

    /// <summary>Body of POST /api/chat/dev/rooms/{orderNumber}/status.</summary>
    internal sealed record DevRoomStatusRequest(string OrderStatus, string? TripStatus);

    private static async Task<Results<NoContent, NotFound>> SetStatusAsync(
        string orderNumber, DevRoomStatusRequest request, ClaimsPrincipal user, InMemoryChatParticipantResolver orders,
        CancellationToken cancellationToken)
    {
        // Only someone in the room, like every chat route.
        if (await orders.FindOrderAsync(orderNumber, cancellationToken) is not { } order || order.Member(user.GetUserId()) is null)
        {
            return TypedResults.NotFound();
        }

        await orders.SaveAsync(order with { OrderStatus = request.OrderStatus, TripStatus = request.TripStatus });
        return TypedResults.NoContent();
    }

    private static async Task<Results<Ok<string[]>, ForbidHttpResult>> JoinAsync(
        ClaimsPrincipal user, InMemoryChatParticipantResolver orders, CancellationToken cancellationToken)
    {
        // Sample rooms only for the seeded test accounts; status changes need a member, so this guards both routes.
        if (!DraftsOptions.IsSampleAccount(user.FindFirstValue("email")))
        {
            return TypedResults.Forbid();
        }

        // The group policy already limits this to the four chat roles.
        var role = Enum.Parse<ChatRole>(user.FindFirstValue("role")!, ignoreCase: true);
        var me = new ChatMember(
            user.GetUserId(),
            user.FindFirstValue("name") ?? "Test user",
            role,
            role switch
            {
                ChatRole.Customer => "Customer · FleetSync Test Customer (Pvt) Ltd",
                ChatRole.Driver => "Driver · DEV-DRV-0001",
                ChatRole.Mechanic => "Mechanic · MEC-DEV",
                _ => "Coordinator",
            },
            role is ChatRole.Customer or ChatRole.Driver ? "077 000 0000" : null);

        var joined = new List<string>();
        foreach (var sample in Samples.Where(s => s.Roles.Contains(role)))
        {
            var order = await orders.FindOrderAsync(sample.Order.OrderNumber, cancellationToken) ?? sample.Order;
            await orders.SaveAsync(order with { Members = [.. order.Members.Where(m => m.Role != role), me] });
            joined.Add(sample.Order.OrderNumber);
        }

        return TypedResults.Ok(joined.ToArray());
    }

    private static ChatOrder Order(string id, string number, string? tripNumber, string orderStatus, string? tripStatus) =>
        new(Guid.Parse(id), number, tripNumber is null ? null : Guid.CreateVersion7(), tripNumber,
            "FleetSync Test Customer (Pvt) Ltd", "Colombo 10 → Negombo", orderStatus, tripStatus, []);
}
