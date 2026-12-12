namespace FleetSync.Modules.Trips.Domain;

// Values agreed in trips-driver-module-plan.md §2 (DI-31). Stored as strings; sent as kebab-case JSON ("in-progress").

/// <summary>Where a trip is in its life; the same for every role.</summary>
internal enum TripStatus
{
    /// <summary>Created, not yet fully assigned (vehicle, driver and mechanic: DI-09).</summary>
    Draft,
    Assigned,
    InProgress,
    Completed,
    Cancelled,
}

/// <summary>
/// The driver's finer progress inside a trip. Never stored: worked out from <c>StartedAt</c>,
/// <c>CargoPickedUpAt</c> and <c>DeliveredAt</c>, so it can't disagree with them.
/// </summary>
internal enum TripStage
{
    NotStarted,
    Started,
    PickedUp,
    Delivered,
}

/// <summary>A driver step: the transitions of the driver's state machine (<see cref="Trip.Allows"/>).</summary>
internal enum DriverStep
{
    Start,
    Pickup,
    Deliver,
    Complete,
}

/// <summary>How the cargo looked when the driver loaded it (driver plan, pickup step).</summary>
internal enum PickupCargoCondition
{
    AllLoaded,
    FewerThanOrdered,
    Damaged,
}

/// <summary>How the cargo arrived, as the receiver confirmed it on the proof of delivery (plan §4).</summary>
internal enum DeliveredCargoCondition
{
    AllReceived,
    SomeMissing,
    Damaged,
}

/// <summary>Something that happened to a trip: the coordinator's Activity list and lifecycle steps (DI-38).</summary>
internal enum TripEventType
{
    Created,
    Assigned,
    Reassigned,
    Rescheduled,
    Started,
    PickedUp,
    Delivered,
    Completed,
    Cancelled,
}
