using FleetSync.Modules.Auth.Contracts;
using FleetSync.Modules.Fleet.Contracts;
using FleetSync.Modules.Trips.Application.Common;
using static FleetSync.Modules.Trips.Application.Availability.AvailabilityRules;

namespace FleetSync.Modules.Trips.Application.Availability;

/// <summary>The vehicle, driver and mechanic chosen for a trip, after the fixed rules passed.</summary>
internal sealed record Assignment(VehicleInfo Vehicle, StaffDriver Driver, StaffMechanic Mechanic);

/// <summary>
/// Checks a chosen vehicle, driver and mechanic for a trip (trips-availability-plan.md §5). Create and reassign both use
/// it, in two steps: <see cref="CheckAsync"/> (fixed rules, before the transaction) and
/// <see cref="LockAndFindClashAsync"/> (inside the transaction: lock, then re-check overlaps).
/// </summary>
internal sealed class AssignmentChecker(IVehicleDirectory vehicles, IStaffDirectory staff, TripBookings bookings)
{
    /// <summary>Vehicle status, size and capacity; driver account and licence; mechanic account.</summary>
    public async Task<Result<Assignment>> CheckAsync(
        VehicleType requiredType, decimal cargoWeightKg, Guid vehicleId, Guid driverId, Guid mechanicId,
        DateTimeOffset plannedEnd, CancellationToken cancellationToken)
    {
        var vehicle = await vehicles.FindVehicleAsync(vehicleId, cancellationToken);
        if (vehicle is null)
        {
            return TripErrors.VehicleNotFound(vehicleId);
        }

        var vehicleReasons = VehicleReasons(vehicle, requiredType, cargoWeightKg);
        if (vehicleReasons.Any(Reasons.VehicleSize.Contains))
        {
            return TripErrors.VehicleTooSmall(vehicle.Plate, vehicleReasons);
        }

        if (vehicleReasons.Count > 0)
        {
            return TripErrors.VehicleUnavailable(vehicle.Plate, vehicleReasons, []);
        }

        var driver = await staff.FindDriverAsync(driverId, cancellationToken);
        if (driver is null)
        {
            return TripErrors.DriverUnavailable("This person", ["not-a-driver"], []);
        }

        var driverReasons = DriverReasons(driver, vehicle.VehicleType, plannedEnd);
        if (driverReasons.Contains(Reasons.AccountInactive))
        {
            return TripErrors.DriverUnavailable(driver.FullName, driverReasons, []);
        }

        if (driverReasons.Count > 0)
        {
            return TripErrors.LicenceNotValid(driver.FullName, driverReasons);
        }

        var mechanic = await staff.FindMechanicAsync(mechanicId, cancellationToken);
        if (mechanic is null)
        {
            return TripErrors.MechanicUnavailable("This person", ["not-a-mechanic"], []);
        }

        var mechanicReasons = MechanicReasons(mechanic);
        if (mechanicReasons.Count > 0)
        {
            return TripErrors.MechanicUnavailable(mechanic.FullName, mechanicReasons, []);
        }

        return new Assignment(vehicle, driver, mechanic);
    }

    /// <summary>
    /// Inside the transaction: locks the three resources, then re-checks overlaps with other active trips (the trip being
    /// changed, <paramref name="excludeTripId"/>, doesn't count), so the answer can't change before the save.
    /// </summary>
    public async Task<TripError?> LockAndFindClashAsync(
        Assignment assignment, DateTimeOffset start, DateTimeOffset end, Guid? excludeTripId,
        CancellationToken cancellationToken)
    {
        await bookings.LockAsync(
            [
                (TripBookings.Resource.Vehicle, assignment.Vehicle.Id),
                (TripBookings.Resource.Driver, assignment.Driver.UserId),
                (TripBookings.Resource.Mechanic, assignment.Mechanic.UserId),
            ],
            cancellationToken);

        var booked = await bookings.OverlappingAsync(start, end, excludeTripId, cancellationToken);

        var vehicleClash = Holding(booked, b => b.VehicleId == assignment.Vehicle.Id);
        if (vehicleClash.Count > 0)
        {
            return TripErrors.VehicleUnavailable(assignment.Vehicle.Plate, [Reasons.Booked], vehicleClash);
        }

        var driverClash = Holding(booked, b => b.DriverUserId == assignment.Driver.UserId);
        if (driverClash.Count > 0)
        {
            return TripErrors.DriverUnavailable(assignment.Driver.FullName, [Reasons.Booked], driverClash);
        }

        var mechanicTrips = Holding(booked, b => b.MechanicUserId == assignment.Mechanic.UserId);
        return mechanicTrips.Count >= bookings.MaxTripsPerMechanic
            ? TripErrors.MechanicUnavailable(assignment.Mechanic.FullName, [Reasons.FullyBooked], mechanicTrips)
            : null;
    }

    internal static List<string> Holding(IReadOnlyList<Booking> booked, Func<Booking, bool> holds) =>
        booked.Where(holds).Select(b => b.TripNumber).ToList();
}
