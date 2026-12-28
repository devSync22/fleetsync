using FleetSync.Modules.Auth.Contracts;
using FleetSync.Modules.Chat.Application.Participants;
using FleetSync.Modules.Chat.Domain;
using FleetSync.Modules.Orders.Contracts;
using FleetSync.Modules.Trips.Contracts;

namespace FleetSync.Modules.Chat.Infrastructure.Participants;

/// <summary>
/// Rooms read from the Orders and Trips contracts (chat-module-plan.md §2, DI-45): the order gives the customer, the route
/// and the reviewing coordinator; its current trip (once there is one) gives the coordinator, driver and mechanic. Names
/// and phones come from the Auth contract. Chat keeps no copy.
/// </summary>
internal sealed class ChatParticipantResolver(IOrdersForChat orders, ITripsForChat trips, IStaffDirectory directory)
    : IChatParticipantResolver
{
    public async Task<ChatOrder?> FindOrderAsync(string orderNumber, CancellationToken cancellationToken) =>
        await FactsAsync(orderNumber, cancellationToken) is { } facts
            ? (await ToOrdersAsync([facts], cancellationToken))[0]
            : null;

    public async Task<IReadOnlyList<ChatOrder>> OrdersForUserAsync(Guid userId, CancellationToken cancellationToken)
    {
        // Candidates: the customer's orders (rooms exist from placement) and the orders of the user's trips. Each is read
        // like FindOrderAsync, so the list and the room agree: a driver of a cancelled trip whose order was planned again
        // with someone else isn't on it.
        var numbers = (await orders.ListForCustomerAsync(userId, cancellationToken)).Select(o => o.OrderNumber)
            .Concat((await trips.ListForUserAsync(userId, cancellationToken)).Select(t => t.OrderNumber))
            .Distinct()
            .ToList();

        // shortcut: two reads per room, because the contracts have no batch read; ask Orders/Trips for one if room lists get slow.
        var rooms = new List<(ChatOrderFacts Order, ChatTrip? Trip)>();
        foreach (var number in numbers)
        {
            if (await FactsAsync(number, cancellationToken) is { } facts)
            {
                rooms.Add(facts);
            }
        }

        return (await ToOrdersAsync(rooms, cancellationToken)).Where(o => o.Member(userId) is not null).ToList();
    }

    private async Task<(ChatOrderFacts Order, ChatTrip? Trip)?> FactsAsync(string orderNumber, CancellationToken cancellationToken)
    {
        var order = await orders.FindAsync(orderNumber, cancellationToken);
        return order is null ? null : (order, await trips.FindByOrderAsync(order.OrderNumber, cancellationToken));
    }

    /// <summary>The trip's coordinator once there is a trip, the coordinator who quoted the order before that (DI-33).</summary>
    private static Guid? CoordinatorOf((ChatOrderFacts Order, ChatTrip? Trip) room) =>
        room.Trip?.CoordinatorUserId ?? room.Order.ReviewedByUserId;

    private async Task<IReadOnlyList<ChatOrder>> ToOrdersAsync(
        IReadOnlyList<(ChatOrderFacts Order, ChatTrip? Trip)> rooms, CancellationToken cancellationToken)
    {
        var ids = rooms
            .SelectMany(r => new[] { r.Order.CustomerUserId, CoordinatorOf(r), r.Trip?.DriverUserId, r.Trip?.MechanicUserId })
            .OfType<Guid>()
            .ToHashSet();
        var users = (await directory.FindUsersAsync(ids, cancellationToken)).ToDictionary(u => u.UserId);

        ChatMember Member(Guid id, ChatRole role, string detail) =>
            users.TryGetValue(id, out var user)
                ? new ChatMember(id, user.FullName, role, detail, user.Phone)
                : new ChatMember(id, role.ToString(), role, detail, null);

        return rooms.Select(r =>
        {
            var (order, trip) = r;
            List<ChatMember> members = [Member(order.CustomerUserId, ChatRole.Customer, $"Customer · {order.CompanyName}")];
            if (CoordinatorOf(r) is { } coordinator)
            {
                members.Add(Member(coordinator, ChatRole.Coordinator, "Coordinator"));
            }

            // shortcut: the plan's "Driver · <plate>" needs the trip's vehicle, which ITripsForChat doesn't give (DI-45); add it when it does.
            if (trip?.DriverUserId is { } driver)
            {
                members.Add(Member(driver, ChatRole.Driver, "Driver"));
            }

            if (trip?.MechanicUserId is { } mechanic)
            {
                members.Add(Member(mechanic, ChatRole.Mechanic, "Mechanic"));
            }

            return new ChatOrder(order.OrderId, order.OrderNumber, trip?.TripId, trip?.TripNumber, order.CompanyName,
                $"{order.PickupCity} → {order.DestinationCity}", order.Status, trip?.Status, members);
        }).ToList();
    }
}
