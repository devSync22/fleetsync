using FleetSync.Modules.Auth.Contracts;
using FleetSync.Modules.Fleet.Contracts;
using FleetSync.Modules.Trips.Application.Common;
using FleetSync.Modules.Trips.Domain;
using FleetSync.Modules.Trips.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace FleetSync.Modules.Trips.Application.DriverTrips;

/// <summary>
/// The driver's reads (trips-driver-module-plan.md §4): today's trip, upcoming, history, this week, one trip, and the
/// profile. Every query filters on the signed-in driver, so another driver's trip is simply "not found" (404, never
/// 403, so trip numbers can't be probed).
/// </summary>
internal sealed class DriverTripQueries(
    TripsDbContext db,
    IVehicleDirectory vehicles,
    IStaffDirectory staff,
    ITripOrderDetails orderDetails,
    IDriverProfileDetails profileDetails,
    TimeProvider clock)
{
    /// <summary>
    /// A trip in progress (whatever day it started), otherwise the assigned trip scheduled today, otherwise the one
    /// completed today. Cancelled trips are left out. Null when there is none.
    /// </summary>
    public async Task<DriverTripResponse?> GetTodayAsync(Guid driverUserId, CancellationToken cancellationToken)
    {
        var today = LocalTime.DayOf(clock.GetUtcNow());
        var dayStart = LocalTime.At(today, TimeOnly.MinValue);
        var dayEnd = LocalTime.At(today.AddDays(1), TimeOnly.MinValue);

        var trip = await Mine(driverUserId)
            .Where(t => t.Status == TripStatus.InProgress
                        || (t.PlannedStart >= dayStart && t.PlannedStart < dayEnd
                            && (t.Status == TripStatus.Assigned || t.Status == TripStatus.Completed)))
            .OrderBy(t => t.Status == TripStatus.InProgress ? 0 : t.Status == TripStatus.Assigned ? 1 : 2)
            .ThenBy(t => t.PlannedStart)
            .FirstOrDefaultAsync(cancellationToken);

        return trip is null ? null : (await ToResponsesAsync([trip], cancellationToken))[0];
    }

    /// <summary>Assigned trips on later days (Sri Lanka date), soonest first.</summary>
    public Task<PagedResponse<DriverTripResponse>> GetUpcomingAsync(
        Guid driverUserId, DriverTripPageQuery page, CancellationToken cancellationToken)
    {
        var tomorrow = LocalTime.At(LocalTime.DayOf(clock.GetUtcNow()).AddDays(1), TimeOnly.MinValue);
        var query = Mine(driverUserId)
            .Where(t => t.Status == TripStatus.Assigned && t.PlannedStart >= tomorrow)
            .OrderBy(t => t.PlannedStart);
        return PageAsync(query, page, cancellationToken);
    }

    /// <summary>Completed and cancelled trips, newest first.</summary>
    public Task<PagedResponse<DriverTripResponse>> GetHistoryAsync(
        Guid driverUserId, DriverTripPageQuery page, CancellationToken cancellationToken)
    {
        var query = Mine(driverUserId)
            .Where(t => t.Status == TripStatus.Completed || t.Status == TripStatus.Cancelled)
            .OrderByDescending(t => t.PlannedStart);
        return PageAsync(query, page, cancellationToken);
    }

    /// <summary>Trips completed since Monday 00:00 Sri Lanka time, and the distance driven on them.</summary>
    public async Task<WeeklyStatsResponse> GetWeeklyStatsAsync(Guid driverUserId, CancellationToken cancellationToken)
    {
        var weekStart = LocalTime.WeekStart(clock.GetUtcNow());
        var driven = await Mine(driverUserId)
            .Where(t => t.Status == TripStatus.Completed && t.CompletedAt >= weekStart)
            .Select(t => (t.EndOdometerKm ?? 0) - (t.StartOdometerKm ?? 0))
            .ToListAsync(cancellationToken);
        return new WeeklyStatsResponse(driven.Count, driven.Sum());
    }

    public async Task<Result<DriverTripResponse>> GetTripAsync(
        Guid driverUserId, string tripNumber, CancellationToken cancellationToken)
    {
        var trip = await Mine(driverUserId).FirstOrDefaultAsync(t => t.TripNumber == tripNumber, cancellationToken);
        return trip is null
            ? DriverTripErrors.NotFound(tripNumber)
            : (await ToResponsesAsync([trip], cancellationToken))[0];
    }

    public async Task<Result<DriverProfileResponse>> GetProfileAsync(Guid driverUserId, CancellationToken cancellationToken)
    {
        var driver = await staff.FindDriverAsync(driverUserId, cancellationToken);
        if (driver is null)
        {
            return DriverTripErrors.ProfileNotFound;
        }

        var details = await profileDetails.FindAsync(driverUserId, cancellationToken);
        return new DriverProfileResponse(
            driver.UserId, driver.FullName, driver.Email, driver.Phone, driver.IsActive, driver.LicenceClass,
            driver.LicenceExpiry, details.LicenceNumber, details.Address, details.MemberSince, details.LastSignInAt);
    }

    /// <summary>The trips currently assigned to this driver (a reassigned trip belongs to the new driver).</summary>
    private IQueryable<Trip> Mine(Guid driverUserId) =>
        db.Trips.AsNoTracking().Where(t => t.DriverUserId == driverUserId);

    private async Task<PagedResponse<DriverTripResponse>> PageAsync(
        IQueryable<Trip> query, DriverTripPageQuery page, CancellationToken cancellationToken)
    {
        var (number, size) = (page.PageOrDefault, page.PageSizeOrDefault);
        var total = await query.CountAsync(cancellationToken);
        var trips = await query.Skip((number - 1) * size).Take(size).ToListAsync(cancellationToken);
        return new PagedResponse<DriverTripResponse>(await ToResponsesAsync(trips, cancellationToken), number, size, total);
    }

    /// <summary>Builds the responses with one lookup per source for the whole page, not one per trip.</summary>
    private async Task<IReadOnlyList<DriverTripResponse>> ToResponsesAsync(
        IReadOnlyList<Trip> trips, CancellationToken cancellationToken)
    {
        if (trips.Count == 0)
        {
            return [];
        }

        var vehicleIds = trips.Where(t => t.VehicleId is not null).Select(t => t.VehicleId!.Value).Distinct().ToList();
        var userIds = trips.SelectMany(t => new[] { t.MechanicUserId, t.CreatedByUserId })
            .OfType<Guid>().Distinct().ToList();

        var vehicleById = (await vehicles.FindVehiclesAsync(vehicleIds, cancellationToken)).ToDictionary(v => v.Id);
        var userById = (await staff.FindUsersAsync(userIds, cancellationToken)).ToDictionary(u => u.UserId);
        var orderById = await orderDetails.FindAsync(trips.Select(t => t.OrderId).ToList(), cancellationToken);
        var tripIds = trips.Select(t => t.Id).ToList();
        var notesByTrip = (await db.TripNotes.AsNoTracking()
                .Where(n => tripIds.Contains(n.TripId))
                .OrderBy(n => n.CreatedAt)
                .ToListAsync(cancellationToken))
            .ToLookup(n => n.TripId);

        return trips.Select(trip =>
        {
            var order = orderById.GetValueOrDefault(trip.OrderId);
            var vehicle = trip.VehicleId is { } vehicleId ? vehicleById.GetValueOrDefault(vehicleId) : null;
            return new DriverTripResponse(
                trip.Id,
                trip.TripNumber,
                trip.OrderId,
                trip.OrderNumber,
                trip.CustomerName,
                trip.Status,
                trip.Stage,
                trip.PlannedStart,
                trip.PlannedEnd,
                trip.DeliverBy,
                trip.DistanceKm,
                Location(trip.Pickup, order?.PickupPlaceName),
                Location(trip.Destination, order?.DestinationPlaceName),
                vehicle is null
                    ? null
                    : new DriverTripVehicle(vehicle.Id, vehicle.Plate, vehicle.Description, vehicle.CapacityTonnes,
                        vehicle.CurrentOdometerKm),
                new DriverTripCargo(trip.Cargo.Type, trip.Cargo.Description, trip.Cargo.WeightKg, trip.Cargo.UnitsCount,
                    trip.Cargo.UnitsDetail, trip.Cargo.Handling, trip.Cargo.Note),
                trip.CoordinatorNote,
                People(trip, userById, order),
                trip.StartedAt,
                trip.StartOdometerKm,
                trip.CargoPickedUpAt,
                trip.DeliveredAt,
                trip.CompletedAt,
                trip.EndOdometerKm,
                trip.CancelledAt,
                notesByTrip[trip.Id].Select(n => new TripNoteResponse(n.Id, n.Text, n.CreatedAt)).ToList(),
                // shortcut: vehicle issues belong to Maintenance (KAN-326, Arawindi); 0 until it reports them. DI-41.
                0);
        }).ToList();
    }

    private static DriverTripLocation Location(TripStop stop, string? placeName) =>
        new(placeName, stop.Address, stop.City, stop.ContactName, stop.ContactPhone);

    /// <summary>Customer, mechanic and coordinator, in the order the app lists them.</summary>
    private static List<DriverTripPerson> People(
        Trip trip, Dictionary<Guid, UserSummary> userById, TripOrderDetails? order)
    {
        var people = new List<DriverTripPerson>
        {
            new(null, order?.CustomerContactName, TripPersonRole.Customer, trip.CustomerName, null),
        };
        if (trip.MechanicUserId is { } mechanicId && userById.TryGetValue(mechanicId, out var mechanic))
        {
            people.Add(new(mechanic.UserId, mechanic.FullName, TripPersonRole.Mechanic, null, mechanic.Phone));
        }

        if (userById.TryGetValue(trip.CreatedByUserId, out var coordinator))
        {
            people.Add(new(coordinator.UserId, coordinator.FullName, TripPersonRole.Coordinator, null, coordinator.Phone));
        }

        return people;
    }
}

internal static class DriverTripErrors
{
    public static TripError NotFound(string tripNumber) => new(
        "trips.not_found",
        StatusCodes.Status404NotFound,
        "Trip not found",
        $"{tripNumber} doesn't exist or isn't assigned to you.");

    public static readonly TripError ProfileNotFound = new(
        "trips.driver_profile_not_found",
        StatusCodes.Status404NotFound,
        "Driver profile not found",
        "Your driver details aren't on file yet. Ask a Fleet Administrator to check your account.");
}
