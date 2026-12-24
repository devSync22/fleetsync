namespace FleetSync.Modules.Trips.Contracts;

/// <summary>What the Reports module reads from Trips (reports-plan.md §2). Read-only.</summary>
public interface ITripsForReports
{
    /// <summary>
    /// Trips that matter for the window [<paramref name="from"/>, <paramref name="to"/>): completed or cancelled in
    /// it, or assigned / in progress / completed and running during it (started → completed, or the planned window).
    /// </summary>
    Task<IReadOnlyList<ReportTrip>> ListTripsAsync(
        DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken = default);
}

/// <summary>
/// A trip as reports see it. <see cref="Status"/> is the API's kebab-case value ("in-progress");
/// <see cref="RequiredVehicleType"/> is the quotation's vehicle type as the API writes it ("light-5", "heavy-9", "heavy-14").
/// </summary>
public sealed record ReportTrip(
    Guid TripId,
    string TripNumber,
    Guid OrderId,
    string CustomerName,
    string Status,
    string RequiredVehicleType,
    Guid? VehicleId,
    Guid? DriverUserId,
    DateTimeOffset PlannedStart,
    DateTimeOffset PlannedEnd,
    DateTimeOffset? StartedAt,
    DateTimeOffset? CompletedAt,
    DateTimeOffset? CancelledAt,
    int? StartOdometerKm,
    int? EndOdometerKm);
