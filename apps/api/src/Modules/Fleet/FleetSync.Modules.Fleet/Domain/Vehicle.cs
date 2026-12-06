using System.Text.RegularExpressions;
using FleetSync.Modules.Fleet.Contracts;

namespace FleetSync.Modules.Fleet.Domain;

/// <summary>
/// A company vehicle (EER VEHICLE, DI-11), minimal version (trips-availability-plan.md §2.1). Owns its odometer
/// readings, which never go down. Vehicles are never deleted: they are retired.
/// </summary>
internal sealed partial class Vehicle
{
    private readonly List<OdometerReading> _readings = [];

    private Vehicle()
    {
        Plate = null!;
        Model = null!;
        HomeBase = null!;
    }

    public Guid Id { get; private set; }

    /// <summary>"WP LB-4521": upper case, single spaces. Unique.</summary>
    public string Plate { get; private set; }

    public string? Make { get; private set; }

    public string Model { get; private set; }

    public VehicleType VehicleType { get; private set; }

    public decimal CapacityTonnes { get; private set; }

    /// <summary>Where the vehicle is kept: "Kurunegala yard", "Colombo depot".</summary>
    public string HomeBase { get; private set; }

    public VehicleStatus Status { get; private set; }

    /// <summary>The latest reading's value; kept here so lists don't read the history.</summary>
    public int CurrentOdometerKm { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>PostgreSQL <c>xmin</c>: two readings saved at the same moment can't both win.</summary>
    public uint Version { get; private set; }

    /// <summary>The readings loaded with the vehicle (all of them only when the query includes them).</summary>
    public IReadOnlyCollection<OdometerReading> Readings => _readings;

    /// <summary>Adds a vehicle with its first odometer reading (source <c>manual</c>).</summary>
    public static Vehicle Register(
        string plate,
        string? make,
        string model,
        VehicleType vehicleType,
        decimal capacityTonnes,
        string homeBase,
        int odometerKm,
        Guid? registeredByUserId,
        DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(model);
        ArgumentException.ThrowIfNullOrWhiteSpace(homeBase);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacityTonnes);
        ArgumentOutOfRangeException.ThrowIfNegative(odometerKm);

        var vehicle = new Vehicle
        {
            Id = Guid.CreateVersion7(),
            Plate = NormalizePlate(plate),
            Make = string.IsNullOrWhiteSpace(make) ? null : make.Trim(),
            Model = model.Trim(),
            VehicleType = vehicleType,
            CapacityTonnes = capacityTonnes,
            HomeBase = homeBase.Trim(),
            Status = VehicleStatus.Available,
            CurrentOdometerKm = odometerKm,
            CreatedAt = now,
        };

        vehicle._readings.Add(new OdometerReading(vehicle.Id, odometerKm, OdometerSource.Manual, registeredByUserId, now));
        return vehicle;
    }

    /// <summary>
    /// Records a reading. Equal to the latest is allowed (a trip starts where the last one ended); lower is refused
    /// (FR: odometer readings never decrease).
    /// </summary>
    public OdometerReading RecordReading(int valueKm, OdometerSource source, Guid recordedByUserId, DateTimeOffset now)
    {
        if (!CanRecord(valueKm))
        {
            throw new FleetRuleException(
                FleetErrorCodes.OdometerBelowLast,
                $"{Plate} is at {CurrentOdometerKm} km; a reading of {valueKm} km would go backwards.");
        }

        var reading = new OdometerReading(Id, valueKm, source, recordedByUserId, now);
        _readings.Add(reading);
        CurrentOdometerKm = valueKm;
        return reading;
    }

    /// <summary>Whether <paramref name="valueKm"/> is not lower than the latest reading.</summary>
    public bool CanRecord(int valueKm) => valueKm >= CurrentOdometerKm;

    /// <summary>Available, under maintenance, out of service or retired. A retired vehicle stays retired.</summary>
    public void ChangeStatus(VehicleStatus status)
    {
        if (Status == VehicleStatus.Retired && status != VehicleStatus.Retired)
        {
            throw new FleetRuleException("fleet.vehicle_retired", $"{Plate} is retired and can't be brought back.");
        }

        Status = status;
    }

    /// <summary>"wp  lb-4521 " → "WP LB-4521", so the same plate typed twice is the same plate.</summary>
    public static string NormalizePlate(string plate)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(plate);
        return Spaces().Replace(plate.Trim(), " ").ToUpperInvariant();
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
