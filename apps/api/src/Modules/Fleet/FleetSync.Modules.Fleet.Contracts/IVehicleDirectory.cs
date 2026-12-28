namespace FleetSync.Modules.Fleet.Contracts;

/// <summary>
/// How other modules read vehicles (trips-availability-plan.md §2.1): the Trips module's candidates, trip details and
/// availability day. Read-only; the Fleet module owns the data.
/// </summary>
public interface IVehicleDirectory
{
    /// <summary>Every vehicle that isn't retired, ordered by plate.</summary>
    Task<IReadOnlyList<VehicleInfo>> ListVehiclesAsync(CancellationToken cancellationToken = default);

    /// <summary>One vehicle by id (retired ones too, so old trips still show their vehicle), or null.</summary>
    Task<VehicleInfo?> FindVehicleAsync(Guid vehicleId, CancellationToken cancellationToken = default);

    /// <summary>The vehicles with these ids that exist, in no particular order.</summary>
    Task<IReadOnlyList<VehicleInfo>> FindVehiclesAsync(
        IReadOnlyCollection<Guid> vehicleIds, CancellationToken cancellationToken = default);

    /// <summary>One vehicle by plate ("wp lb-4521" finds "WP LB-4521"), or null.</summary>
    Task<VehicleInfo?> FindVehicleByPlateAsync(string plate, CancellationToken cancellationToken = default);
}

/// <summary>A vehicle as other modules see it.</summary>
public sealed record VehicleInfo(
    Guid Id,
    string Plate,
    string? Make,
    string Model,
    VehicleType VehicleType,
    decimal CapacityTonnes,
    string HomeBase,
    VehicleStatus Status,
    int CurrentOdometerKm)
{
    /// <summary>"Isuzu Forward", or just the model when the make isn't known.</summary>
    public string Description => Make is null ? Model : $"{Make} {Model}";
}
