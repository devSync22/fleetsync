using System.Text.Json;
using FleetSync.Modules.Fleet.Contracts;
using FleetSync.Modules.Trips.Contracts;
using FleetSync.Modules.Trips.Domain;
using FleetSync.Modules.Trips.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FleetSync.Modules.Trips.Application.ForReports;

/// <summary>The Trips side of <see cref="ITripsForReports"/>: one read-only query on the module's own context.</summary>
internal sealed class TripsForReports(TripsDbContext db) : ITripsForReports
{
    public async Task<IReadOnlyList<ReportTrip>> ListTripsAsync(
        DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken = default)
    {
        var trips = await db.Trips.AsNoTracking()
            .Where(t =>
                (t.CompletedAt >= from && t.CompletedAt < to)
                || (t.CancelledAt >= from && t.CancelledAt < to)
                || ((t.Status == TripStatus.Assigned || t.Status == TripStatus.InProgress || t.Status == TripStatus.Completed)
                    && (t.StartedAt ?? t.PlannedStart) < to
                    && (t.Status == TripStatus.InProgress || (t.CompletedAt ?? t.PlannedEnd) >= from)))
            .OrderBy(t => t.PlannedStart)
            .ToListAsync(cancellationToken);

        return trips.Select(t => new ReportTrip(
                t.Id,
                t.TripNumber,
                t.OrderId,
                t.CustomerName,
                JsonNamingPolicy.KebabCaseLower.ConvertName(t.Status.ToString()),
                VehicleTypeName(t.RequiredVehicleType),
                t.VehicleId,
                t.DriverUserId,
                t.PlannedStart,
                t.PlannedEnd,
                t.StartedAt,
                t.CompletedAt,
                t.CancelledAt,
                t.StartOdometerKm,
                t.EndOdometerKm))
            .ToList();
    }

    private static string VehicleTypeName(VehicleType type) => type switch
    {
        VehicleType.Light5t => "light-5",
        VehicleType.Heavy9t => "heavy-9",
        VehicleType.Heavy14t => "heavy-14",
        _ => type.ToString(),
    };
}
