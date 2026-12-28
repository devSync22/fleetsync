namespace FleetSync.Modules.Trips.Contracts;

/// <summary>
/// What the customer side (the Orders module's customer endpoints) reads from Trips to show an order's trip: who
/// carries it, with which vehicle, in which window, and how far it has got. Read-only. The caller checks that the
/// customer may see the order; this only answers by order number.
/// </summary>
public interface ITripsForCustomers
{
    /// <summary>
    /// The order's current trip ("ORD-1053", any case): the one that isn't cancelled, otherwise the latest cancelled one
    /// (the same rule as <see cref="ITripsForChat.FindByOrderAsync"/>). Null when the order never had a trip.
    /// </summary>
    Task<CustomerTrip?> FindForOrderAsync(string orderNumber, CancellationToken cancellationToken = default);
}

/// <summary>
/// A trip as the customer sees it. <see cref="Status"/> is the Trips API's value ("draft", "assigned", "in-progress",
/// "completed", "cancelled"). <see cref="VehiclePlate"/> and <see cref="DriverName"/> are null while the trip is a
/// draft, and when the vehicle or the driver's account can't be found. Times are UTC.
/// </summary>
public sealed record CustomerTrip(
    string TripNumber,
    string Status,
    string? VehiclePlate,
    string? DriverName,
    DateTimeOffset PlannedStart,
    DateTimeOffset PlannedEnd,
    DateTimeOffset? StartedAt,
    DateTimeOffset? CargoPickedUpAt,
    DateTimeOffset? CompletedAt);
