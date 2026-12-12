using System.Collections.Concurrent;
using FleetSync.Modules.Chat.Application.Participants;
using FleetSync.Modules.Chat.Application.Realtime;

namespace FleetSync.Modules.Chat.Infrastructure.Participants;

/// <summary>
/// Orders kept in memory, filled by the development join endpoint and by tests.
/// shortcut: stands in for the Orders/Trips/Auth contracts (empty after a restart); replace it with the real resolver
/// in ChatModule when those contracts exist (chat-module-plan.md §11).
/// </summary>
internal sealed class InMemoryChatParticipantResolver(ChatEvents events) : IChatParticipantResolver
{
    private readonly ConcurrentDictionary<string, ChatOrder> _orders = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Adds the order, or replaces it (members, statuses) when its number is already known. After the save, a changed
    /// status or member list sends RoomUpdated to the room; the real resolver does the same when Orders/Trips events arrive.
    /// </summary>
    public async Task SaveAsync(ChatOrder order)
    {
        var previous = _orders.GetValueOrDefault(order.OrderNumber);
        _orders[order.OrderNumber] = order;

        if (previous is not null
            && (previous.OrderStatus != order.OrderStatus
                || previous.TripStatus != order.TripStatus
                || !previous.Members.Select(m => m.UserId).Order().SequenceEqual(order.Members.Select(m => m.UserId).Order())))
        {
            await events.RoomUpdatedAsync(order);
        }
    }

    public Task<ChatOrder?> FindOrderAsync(string orderNumber, CancellationToken cancellationToken) =>
        Task.FromResult(_orders.GetValueOrDefault(orderNumber));

    public Task<IReadOnlyList<ChatOrder>> OrdersForUserAsync(Guid userId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ChatOrder>>(_orders.Values.Where(o => o.Member(userId) is not null).ToList());
}
