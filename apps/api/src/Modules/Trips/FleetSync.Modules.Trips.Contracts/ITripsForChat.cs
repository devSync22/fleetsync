namespace FleetSync.Modules.Trips.Contracts;

/// <summary>
/// What the Chat module reads from Trips to know who is on an order's room once it has a trip (chat-module-plan.md §2,
/// DI-45, issue #73). Read-only.
/// </summary>
public interface ITripsForChat
{
    /// <summary>
    /// The order's current trip ("ORD-1053", any case): the one that isn't cancelled, otherwise the latest cancelled one
    /// (so the room can show the trip was cancelled). Null when the order never had a trip.
    /// </summary>
    Task<ChatTrip?> FindByOrderAsync(string orderNumber, CancellationToken cancellationToken = default);

    /// <summary>
    /// Every trip on which the user is now the coordinator, the driver or the mechanic, newest planned start first. Someone
    /// taken off a trip by a reassignment is no longer on it.
    /// </summary>
    Task<IReadOnlyList<ChatTrip>> ListForUserAsync(Guid userId, CancellationToken cancellationToken = default);
}

/// <summary>
/// A trip as Chat sees it. <see cref="CoordinatorUserId"/> is the coordinator of the latest assignment, or who created
/// the trip while it has none: the same coordinator the trip notifications go to, and the room's coordinator once the
/// order has a trip. <see cref="Status"/> is the Trips API's value ("draft", "assigned", "in-progress", "completed",
/// "cancelled"). Driver and mechanic are null while the trip is a draft.
/// </summary>
public sealed record ChatTrip(
    Guid TripId,
    string TripNumber,
    Guid OrderId,
    string OrderNumber,
    string Status,
    Guid? CoordinatorUserId,
    Guid? DriverUserId,
    Guid? MechanicUserId);
