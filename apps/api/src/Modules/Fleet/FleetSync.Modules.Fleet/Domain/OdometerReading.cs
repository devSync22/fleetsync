using FleetSync.Modules.Fleet.Contracts;

namespace FleetSync.Modules.Fleet.Domain;

/// <summary>One odometer reading of a vehicle (DI-10). Never edited or deleted: the readings are the vehicle's history.</summary>
internal sealed class OdometerReading
{
    private OdometerReading()
    {
    }

    internal OdometerReading(Guid vehicleId, int valueKm, OdometerSource source, Guid? recordedByUserId, DateTimeOffset recordedAt)
    {
        Id = Guid.CreateVersion7();
        VehicleId = vehicleId;
        ValueKm = valueKm;
        Source = source;
        RecordedByUserId = recordedByUserId;
        RecordedAt = recordedAt;
    }

    public Guid Id { get; private set; }

    public Guid VehicleId { get; private set; }

    public int ValueKm { get; private set; }

    public OdometerSource Source { get; private set; }

    /// <summary>Who recorded it; null for the reading entered when the vehicle was registered by the system.</summary>
    public Guid? RecordedByUserId { get; private set; }

    public DateTimeOffset RecordedAt { get; private set; }
}
