using System.Collections.Concurrent;
using FleetSync.Modules.Chat.Application.Participants;

namespace FleetSync.Modules.Chat.Infrastructure.Participants;

/// <summary>
/// Orders kept in memory, filled by the development join endpoint and by tests.
/// shortcut: stands in for the Orders/Trips/Auth contracts (empty after a restart); replace it with the real resolver
/// in ChatModule when those contracts exist (chat-module-plan.md §11).
/// </summary>
internal sealed class InMemoryChatParticipantResolver : IChatParticipantResolver
{
    private readonly ConcurrentDictionary<string, ChatOrder> _orders = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Adds the order, or replaces it (members, statuses) when its number is already known.</summary>
    public void Save(ChatOrder order) => _orders[order.OrderNumber] = order;

    public Task<ChatOrder?> FindOrderAsync(string orderNumber, CancellationToken cancellationToken) =>
        Task.FromResult(_orders.GetValueOrDefault(orderNumber));

    public Task<IReadOnlyList<ChatOrder>> OrdersForUserAsync(Guid userId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ChatOrder>>(_orders.Values.Where(o => o.Member(userId) is not null).ToList());
}
