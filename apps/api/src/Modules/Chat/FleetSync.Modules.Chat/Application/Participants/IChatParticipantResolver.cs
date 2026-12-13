using FleetSync.Modules.Chat.Domain;

namespace FleetSync.Modules.Chat.Application.Participants;

/// <summary>
/// Who is on an order and in which role (chat-module-plan.md §2, §7). Chat code depends only on this interface:
/// the real implementation will read the Orders, Trips and Auth contracts; until they exist the in-memory one is used.
/// </summary>
internal interface IChatParticipantResolver
{
    /// <summary>The order with its current members, or null when no such order exists.</summary>
    Task<ChatOrder?> FindOrderAsync(string orderNumber, CancellationToken cancellationToken);

    /// <summary>Every order the user is currently a member of.</summary>
    Task<IReadOnlyList<ChatOrder>> OrdersForUserAsync(Guid userId, CancellationToken cancellationToken);
}

/// <summary>An order as chat sees it. Members: the customer, the reviewing coordinator, and the trip's driver and mechanic.</summary>
internal sealed record ChatOrder(
    Guid OrderId,
    string OrderNumber,
    Guid? TripId,
    string? TripNumber,
    string CustomerName,
    string Route,
    string OrderStatus,
    string? TripStatus,
    IReadOnlyList<ChatMember> Members)
{
    public ChatMember? Member(Guid userId) => Members.FirstOrDefault(m => m.UserId == userId);

    public bool HasCoordinator => Members.Any(m => m.Role == ChatRole.Coordinator);

    public bool IsReadOnly => ChatRules.IsReadOnly(OrderStatus, TripStatus);
}

/// <summary>A person on the order. <see cref="Detail"/> is the line under the name ("Driver · CP LF-2210").</summary>
internal sealed record ChatMember(Guid UserId, string Name, ChatRole Role, string Detail, string? Phone);
