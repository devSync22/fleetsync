namespace FleetSync.Modules.Trips.Domain;

/// <summary>
/// One assignment of a vehicle, driver and mechanic to a trip (DI-08, FR-TRIP-007). Never edited except to close it
/// when a reassignment replaces it; the rows are the trip's assignment history.
/// </summary>
internal sealed class TripAssignment
{
    private TripAssignment()
    {
    }

    internal TripAssignment(
        Guid tripId, Guid vehicleId, Guid driverUserId, Guid mechanicUserId, Guid assignedByUserId, string? reason,
        DateTimeOffset now)
    {
        Id = Guid.CreateVersion7(now);
        TripId = tripId;
        VehicleId = vehicleId;
        DriverUserId = driverUserId;
        MechanicUserId = mechanicUserId;
        AssignedByUserId = assignedByUserId;
        AssignedAt = now;
        Reason = reason;
    }

    public Guid Id { get; private set; }

    public Guid TripId { get; private set; }

    public Guid VehicleId { get; private set; }

    public Guid DriverUserId { get; private set; }

    public Guid MechanicUserId { get; private set; }

    public Guid AssignedByUserId { get; private set; }

    public DateTimeOffset AssignedAt { get; private set; }

    /// <summary>Why the coordinator reassigned; null for the first assignment.</summary>
    public string? Reason { get; private set; }

    /// <summary>When a reassignment replaced it; null while it is the trip's current assignment.</summary>
    public DateTimeOffset? EndedAt { get; private set; }

    public bool IsCurrent => EndedAt is null;

    internal void End(DateTimeOffset now) => EndedAt = now;
}
