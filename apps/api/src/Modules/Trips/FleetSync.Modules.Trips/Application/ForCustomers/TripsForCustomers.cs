using FleetSync.Modules.Auth.Contracts;
using FleetSync.Modules.Fleet.Contracts;
using FleetSync.Modules.Trips.Application.Common;
using FleetSync.Modules.Trips.Contracts;
using FleetSync.Modules.Trips.Domain;
using FleetSync.Modules.Trips.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FleetSync.Modules.Trips.Application.ForCustomers;

/// <summary>
/// The Trips side of <see cref="ITripsForCustomers"/>: a read-only query on the module's own context, with the plate
/// from the Fleet contract and the driver's name from the Auth contract (as the trip screens do).
/// </summary>
internal sealed class TripsForCustomers(TripsDbContext db, IVehicleDirectory vehicles, IStaffDirectory staff) : ITripsForCustomers
{
    public async Task<CustomerTrip?> FindForOrderAsync(string orderNumber, CancellationToken cancellationToken = default)
    {
        var number = orderNumber.Trim().ToUpperInvariant();
        var trips = await db.Trips.AsNoTracking()
            .Where(t => t.OrderNumber == number)
            .ToListAsync(cancellationToken);

        if (CurrentOf(trips) is not { } trip)
        {
            return null;
        }

        var plate = trip.VehicleId is { } vehicleId
            ? (await vehicles.FindVehicleAsync(vehicleId, cancellationToken))?.Plate
            : null;
        var driverName = trip.DriverUserId is { } driverId
            ? (await staff.FindUsersAsync([driverId], cancellationToken)).FirstOrDefault()?.FullName
            : null;

        return ToCustomerTrip(trip, plate, driverName);
    }

    /// <summary>The order's current trip: one that isn't cancelled, otherwise the latest cancelled one (as for Chat).</summary>
    internal static Trip? CurrentOf(IEnumerable<Trip> trips) =>
        trips
            .OrderBy(t => t.Status == TripStatus.Cancelled ? 1 : 0)
            .ThenByDescending(t => t.CreatedAt)
            .FirstOrDefault();

    /// <summary>A draft has no vehicle or driver yet, whatever was looked up.</summary>
    internal static CustomerTrip ToCustomerTrip(Trip trip, string? vehiclePlate, string? driverName)
    {
        var draft = trip.Status == TripStatus.Draft;
        return new CustomerTrip(
            trip.TripNumber,
            TripErrors.Kebab(trip.Status),
            draft ? null : vehiclePlate,
            draft ? null : driverName,
            trip.PlannedStart,
            trip.PlannedEnd,
            trip.StartedAt,
            trip.CargoPickedUpAt,
            trip.CompletedAt);
    }
}
