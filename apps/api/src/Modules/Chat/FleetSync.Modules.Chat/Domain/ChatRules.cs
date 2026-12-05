namespace FleetSync.Modules.Chat.Domain;

/// <summary>Who may message whom (DI-21) and when a room is read-only (chat-module-plan.md §2). The only place these rules live.</summary>
internal static class ChatRules
{
    // Orders plan §3 and Trips values (DI-31 default spelling).
    private static readonly HashSet<string> ClosedOrderStatuses = ["completed", "cancelled", "declined", "quotation-expired"];
    private static readonly HashSet<string> ClosedTripStatuses = ["completed", "cancelled"];

    /// <summary>Deny by default: only the pairs listed here may chat; nobody is listed with their own role.</summary>
    public static bool CanMessage(ChatRole sender, ChatRole recipient) => (sender, recipient) switch
    {
        (ChatRole.Coordinator, ChatRole.Customer or ChatRole.Driver or ChatRole.Mechanic) => true,
        (ChatRole.Customer, ChatRole.Coordinator) => true,
        (ChatRole.Driver, ChatRole.Coordinator or ChatRole.Mechanic) => true,
        (ChatRole.Mechanic, ChatRole.Coordinator or ChatRole.Driver) => true,
        _ => false,
    };

    /// <summary>History stays readable; sending is refused (chat.room_closed).</summary>
    public static bool IsReadOnly(string orderStatus, string? tripStatus) =>
        ClosedOrderStatuses.Contains(orderStatus) || (tripStatus is not null && ClosedTripStatuses.Contains(tripStatus));
}
