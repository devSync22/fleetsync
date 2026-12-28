namespace FleetSync.Modules.Trips.Contracts;

/// <summary>
/// Something that happened to a trip, published in-process after the change is committed (driver plan §7). A module
/// reacts by registering an <see cref="ITripEventHandler{TEvent}"/>. A handler that fails is logged and never undoes
/// the trip.
/// </summary>
public interface ITripEvent
{
    Guid TripId { get; }

    string TripNumber { get; }

    Guid OrderId { get; }

    string OrderNumber { get; }

    DateTimeOffset OccurredAt { get; }
}

/// <summary>Reacts to one kind of trip event. Register it as a scoped service in the reacting module.</summary>
public interface ITripEventHandler<in TEvent>
    where TEvent : ITripEvent
{
    Task HandleAsync(TEvent tripEvent, CancellationToken cancellationToken);
}

/// <summary>The trip got its vehicle, driver and mechanic for the first time.</summary>
public sealed record TripAssigned(
    Guid TripId, string TripNumber, Guid OrderId, string OrderNumber,
    Guid VehicleId, Guid DriverUserId, Guid MechanicUserId, Guid CoordinatorUserId,
    DateTimeOffset PlannedStart, DateTimeOffset OccurredAt) : ITripEvent;

/// <summary>
/// The coordinator changed an assigned trip (reassignment or new times). The previous people are included so both the
/// old and the new driver or mechanic can be told.
/// </summary>
public sealed record TripUpdated(
    Guid TripId, string TripNumber, Guid OrderId, string OrderNumber,
    Guid VehicleId, Guid DriverUserId, Guid MechanicUserId, Guid CoordinatorUserId,
    Guid? PreviousDriverUserId, Guid? PreviousMechanicUserId,
    DateTimeOffset PlannedStart, string? Reason, DateTimeOffset OccurredAt) : ITripEvent;

public sealed record TripStarted(
    Guid TripId, string TripNumber, Guid OrderId, string OrderNumber,
    Guid DriverUserId, Guid? MechanicUserId, DateTimeOffset OccurredAt) : ITripEvent;

public sealed record CargoPickedUp(
    Guid TripId, string TripNumber, Guid OrderId, string OrderNumber,
    Guid DriverUserId, Guid? MechanicUserId, DateTimeOffset OccurredAt) : ITripEvent;

public sealed record TripDelivered(
    Guid TripId, string TripNumber, Guid OrderId, string OrderNumber,
    Guid DriverUserId, Guid? MechanicUserId, DateTimeOffset OccurredAt) : ITripEvent;

public sealed record TripCompleted(
    Guid TripId, string TripNumber, Guid OrderId, string OrderNumber,
    Guid DriverUserId, Guid? MechanicUserId, DateTimeOffset OccurredAt) : ITripEvent;

/// <summary>
/// The coordinator cancelled the trip and its order. <see cref="AwaitsRefund"/> is true when the order was paid: the
/// refund process (after the PayHere gateway, trips-availability-plan.md §6) refunds it in full.
/// </summary>
public sealed record TripCancelled(
    Guid TripId, string TripNumber, Guid OrderId, string OrderNumber,
    Guid? DriverUserId, Guid? MechanicUserId, Guid CoordinatorUserId,
    string Reason, bool AwaitsRefund, DateTimeOffset OccurredAt) : ITripEvent;
