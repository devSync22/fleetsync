namespace FleetSync.Modules.Orders.Contracts;

/// <summary>
/// What the Chat module reads from Orders to know who is on an order's room (chat-module-plan.md §2, DI-45, issue #73).
/// Read-only. Chat combines it with <c>ITripsForChat</c> once the order has a trip.
/// </summary>
public interface IOrdersForChat
{
    /// <summary>The order with this number ("ORD-1053", any case), or null.</summary>
    Task<ChatOrderFacts?> FindAsync(string orderNumber, CancellationToken cancellationToken = default);

    /// <summary>Every order the customer placed, newest first: the customer's rooms exist from order placement.</summary>
    Task<IReadOnlyList<ChatOrderFacts>> ListForCustomerAsync(
        Guid customerUserId, CancellationToken cancellationToken = default);
}

/// <summary>
/// An order as Chat sees it. <see cref="ReviewedByUserId"/> is the coordinator who quoted it: the room's coordinator
/// until a trip exists (DI-33), null before the review. <see cref="Status"/> is the Orders API's kebab-case value
/// ("pending-review", "quoted", "trip-scheduled", "quotation-expired"…).
/// </summary>
public sealed record ChatOrderFacts(
    Guid OrderId,
    string OrderNumber,
    Guid CustomerUserId,
    string CompanyName,
    Guid? ReviewedByUserId,
    string PickupCity,
    string DestinationCity,
    string Status);
