using System.Data.Common;

namespace FleetSync.Modules.Fleet.Contracts;

/// <summary>
/// Records a vehicle's odometer (DI-10). Called by the driver's start and complete trip endpoints
/// (trips-driver-module-plan.md §7) and later by Maintenance. A reading lower than the vehicle's latest is refused.
/// </summary>
public interface IOdometerRecorder
{
    /// <summary>Records the reading in its own transaction.</summary>
    Task<OdometerResult> RecordOdometerReadingAsync(
        RecordOdometerReading reading, CancellationToken cancellationToken = default);

    /// <summary>
    /// Records the reading <b>inside the caller's transaction</b> (trips-availability-plan.md §6), so a trip start and
    /// its reading commit or roll back together. On failure, roll the transaction back.
    /// </summary>
    Task<OdometerResult> RecordOdometerReadingAsync(
        RecordOdometerReading reading, DbTransaction transaction, CancellationToken cancellationToken = default);
}

/// <summary>One odometer reading to record.</summary>
public sealed record RecordOdometerReading(
    Guid VehicleId,
    int ValueKm,
    OdometerSource Source,
    Guid RecordedByUserId);

/// <summary>
/// What happened to a reading. On failure <see cref="ErrorCode"/> is one of <see cref="FleetErrorCodes"/>, so the
/// calling module can pass it on to its client unchanged.
/// </summary>
public sealed record OdometerResult(bool Succeeded, string? ErrorCode, int CurrentOdometerKm, Guid? ReadingId)
{
    public static OdometerResult Recorded(Guid readingId, int currentKm) => new(true, null, currentKm, readingId);

    public static OdometerResult Failed(string errorCode, int currentKm) => new(false, errorCode, currentKm, null);
}

/// <summary>The Fleet module's error codes ("errorCode" in problem responses).</summary>
public static class FleetErrorCodes
{
    public const string VehicleNotFound = "fleet.vehicle_not_found";

    /// <summary>The reading is lower than the vehicle's latest one.</summary>
    public const string OdometerBelowLast = "fleet.odometer_below_last";

    /// <summary>Another reading for the same vehicle was saved at the same moment; read the odometer again.</summary>
    public const string ConcurrentChange = "fleet.concurrent_change";

    /// <summary>A retired vehicle can't be edited or brought back into service.</summary>
    public const string VehicleRetired = "fleet.vehicle_retired";

    /// <summary>Another vehicle already has this plate.</summary>
    public const string PlateTaken = "fleet.plate_taken";

    /// <summary>Another vehicle already has this chassis number.</summary>
    public const string ChassisTaken = "fleet.chassis_taken";
}
