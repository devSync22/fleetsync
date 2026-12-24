using FleetSync.Modules.Auth.Contracts;
using FleetSync.Modules.Fleet.Contracts;
using FleetSync.Modules.Orders.Contracts;
using FleetSync.Modules.Trips.Application.Availability;
using FleetSync.Modules.Trips.Application.Common;
using FleetSync.Modules.Trips.Domain;
using FleetSync.Modules.Trips.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using static FleetSync.Modules.Trips.Application.Availability.AvailabilityRules;

namespace FleetSync.Modules.Trips.Application.CoordinatorTrips;

/// <summary>
/// The coordinator's Create trip flow (trips-availability-plan.md §7, slice 2): orders ready for a trip, the vehicles,
/// drivers and mechanics that fit, and creating the trip — assigned (with the order moved to <c>trip-scheduled</c> in the
/// same transaction) or as a draft.
/// </summary>
internal sealed class TripCreationService(
    TripsDbContext db,
    IOrdersForTrips orders,
    IVehicleDirectory vehicles,
    IStaffDirectory staff,
    TripBookings bookings,
    AssignmentChecker checker,
    TripTransactions transactions,
    ITripNumbers tripNumbers,
    TripNotifier notifier,
    TimeProvider clock)
{
    /// <summary>Accepted, paid orders that have no trip yet — not even a draft — earliest pickup first.</summary>
    public async Task<IReadOnlyList<ReadyOrderResponse>> GetReadyOrdersAsync(CancellationToken cancellationToken)
    {
        var ready = await orders.GetTripReadyOrdersAsync(cancellationToken);
        if (ready.Count == 0)
        {
            return [];
        }

        var orderIds = ready.Select(o => o.OrderId).ToList();
        var withTrip = await db.Trips.AsNoTracking()
            .Where(t => orderIds.Contains(t.OrderId) && t.Status != TripStatus.Cancelled)
            .Select(t => t.OrderId)
            .ToListAsync(cancellationToken);

        return ready.Where(o => !withTrip.Contains(o.OrderId)).Select(ToReadyOrderResponse).ToList();
    }

    public async Task<Result<TripCandidatesResponse>> GetCandidatesAsync(
        TripCandidatesQuery query, CancellationToken cancellationToken)
    {
        var order = await FindReadyOrderAsync(query.OrderNumber!, cancellationToken);
        if (order is null)
        {
            return TripErrors.OrderNotReady(query.OrderNumber!);
        }

        var (start, end) = Window(order, query.PlannedStart, query.PlannedEnd);
        return await BuildCandidatesAsync(order.OrderNumber, order.VehicleType, order.Cargo.WeightKg, start, end,
            excludeTripId: null, cancellationToken);
    }

    /// <summary>
    /// The candidates for changing an existing trip (Change assignment): checked against the trip's own vehicle type,
    /// cargo weight and window (or the new times), with the trip itself left out of the overlap check so its current
    /// vehicle, driver and mechanic don't clash with themselves. Only while the trip can still be changed.
    /// </summary>
    public async Task<Result<TripCandidatesResponse>> GetCandidatesForTripAsync(
        string tripNumber, TripWindowQuery query, CancellationToken cancellationToken)
    {
        var number = TripQueryService.NormalizeNumber(tripNumber);
        var trip = await db.Trips.AsNoTracking().SingleOrDefaultAsync(t => t.TripNumber == number, cancellationToken);
        if (trip is null)
        {
            return TripErrors.NotFound(tripNumber);
        }

        if (!trip.CanBeChanged)
        {
            return TripErrors.InvalidTransition(trip.TripNumber, trip.Status, "reassigned");
        }

        var (start, end) = query is { PlannedStart: { } s, PlannedEnd: { } e }
            ? (s.ToUniversalTime(), e.ToUniversalTime())
            : (trip.PlannedStart, trip.PlannedEnd);
        return await BuildCandidatesAsync(trip.OrderNumber, trip.RequiredVehicleType, trip.Cargo.WeightKg, start, end,
            trip.Id, cancellationToken);
    }

    private async Task<TripCandidatesResponse> BuildCandidatesAsync(
        string orderNumber, VehicleType requiredVehicleType, decimal cargoWeightKg, DateTimeOffset start, DateTimeOffset end,
        Guid? excludeTripId, CancellationToken cancellationToken)
    {
        var booked = await bookings.OverlappingAsync(start, end, excludeTripId, cancellationToken);

        var vehicleList = await vehicles.ListVehiclesAsync(cancellationToken);
        var drivers = await staff.ListActiveDriversAsync(cancellationToken);
        var mechanics = await staff.ListActiveMechanicsAsync(cancellationToken);
        var driverStats = await DriverStatsAsync(drivers.Select(d => d.UserId).ToList(), cancellationToken);

        var vehicleCandidates = vehicleList
            .Select(v =>
            {
                var reasons = VehicleReasons(v, requiredVehicleType, cargoWeightKg);
                var conflicts = Conflicts(booked, b => b.VehicleId == v.Id);
                AddBooked(reasons, conflicts);
                return new VehicleCandidate(v.Id, v.Plate, v.Description, v.VehicleType, v.CapacityTonnes, v.HomeBase,
                    v.Status, v.CurrentOdometerKm, reasons.Count == 0, reasons, conflicts);
            })
            .OrderByDescending(c => c.Available)
            .ThenBy(c => c.VehicleType)
            .ThenBy(c => c.Plate, StringComparer.Ordinal)
            .ToList();

        var driverCandidates = drivers
            .Select(d =>
            {
                var reasons = DriverReasons(d, requiredVehicleType, end);
                var conflicts = Conflicts(booked, b => b.DriverUserId == d.UserId);
                AddBooked(reasons, conflicts);
                var stats = driverStats.GetValueOrDefault(d.UserId);
                return new DriverCandidate(d.UserId, d.FullName, d.Phone, d.LicenceClass, d.LicenceExpiry,
                    stats?.LastTripEndedAt, stats?.TripsThisWeek ?? 0, reasons.Count == 0, reasons, conflicts);
            })
            .OrderByDescending(c => c.Available)
            .ThenBy(c => c.Name, StringComparer.CurrentCulture)
            .ToList();

        var mechanicCandidates = mechanics
            .Select(m =>
            {
                var reasons = MechanicReasons(m);
                var conflicts = Conflicts(booked, b => b.MechanicUserId == m.UserId);
                if (conflicts.Count >= bookings.MaxTripsPerMechanic)
                {
                    reasons.Add(Reasons.FullyBooked);
                }

                return new MechanicCandidate(m.UserId, m.FullName, m.Phone, conflicts.Count, bookings.MaxTripsPerMechanic,
                    reasons.Count == 0, reasons, conflicts);
            })
            .OrderByDescending(c => c.Available)
            .ThenBy(c => c.OverlappingTrips)
            .ThenBy(c => c.Name, StringComparer.CurrentCulture)
            .ToList();

        return new TripCandidatesResponse(orderNumber, start, end, requiredVehicleType, cargoWeightKg,
            (int)bookings.Buffer.TotalMinutes, vehicleCandidates, driverCandidates, mechanicCandidates);
    }

    /// <summary>
    /// Creates the trip. With an assignment, the vehicle, driver and mechanic are checked against the rules, locked,
    /// checked again for overlaps, and the order is marked <c>trip-scheduled</c> — all in one transaction. Then the
    /// driver, mechanic and customer are notified; a notification failure never undoes the trip.
    /// </summary>
    public async Task<Result<CreatedTripResponse>> CreateAsync(
        CreateTripRequest request, Guid coordinatorUserId, CancellationToken cancellationToken)
    {
        var order = await FindReadyOrderAsync(request.OrderNumber, cancellationToken);
        if (order is null)
        {
            return TripErrors.OrderNotReady(request.OrderNumber);
        }

        var (start, end) = Window(order, request.PlannedStart, request.PlannedEnd);

        Assignment? assignment = null;
        if (request is { VehicleId: { } vehicleId, DriverUserId: { } driverId, MechanicUserId: { } mechanicId })
        {
            var checkedAssignment = await checker.CheckAsync(
                order.VehicleType, order.Cargo.WeightKg, vehicleId, driverId, mechanicId, end, cancellationToken);
            if (!checkedAssignment.IsSuccess)
            {
                return checkedAssignment.Error;
            }

            assignment = checkedAssignment.Value;
        }

        var outcome = await transactions.RunAsync<Result<Trip>>(
            async transaction =>
            {
                if (assignment is not null)
                {
                    var clash = await checker.LockAndFindClashAsync(assignment, start, end, excludeTripId: null, cancellationToken);
                    if (clash is not null)
                    {
                        return clash;
                    }
                }

                var now = clock.GetUtcNow();
                var trip = Trip.Create(
                    await tripNumbers.NextAsync(cancellationToken), ToTripOrder(order), start, end, coordinatorUserId,
                    request.Note, now);
                if (assignment is not null)
                {
                    trip.Assign(assignment.Vehicle.Id, assignment.Driver.UserId, assignment.Mechanic.UserId,
                        coordinatorUserId, reason: null, now);
                }

                db.Trips.Add(trip);
                try
                {
                    await db.SaveChangesAsync(cancellationToken);
                }
                catch (DbUpdateException exception)
                    when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
                {
                    // IX_Trips_OrderId_NotCancelled: another coordinator created a trip for this order just now.
                    return TripErrors.OrderNotReady(order.OrderNumber);
                }

                if (assignment is not null)
                {
                    var scheduled = await orders.MarkTripScheduledAsync(
                        order.OrderId, trip.Id, trip.TripNumber, coordinatorUserId, transaction, cancellationToken);
                    if (!scheduled.Succeeded)
                    {
                        return scheduled.ErrorCode == OrderErrorCodes.ConcurrentChange
                            ? TripErrors.ConcurrentChange(order.OrderNumber)
                            : TripErrors.OrderNotReady(order.OrderNumber);
                    }
                }

                return trip;
            },
            result => result.IsSuccess,
            cancellationToken);

        if (!outcome.IsSuccess)
        {
            return outcome.Error;
        }

        var created = outcome.Value;
        var notified = assignment is null
            ? []
            : await notifier.NotifyAssignedAsync(created, order.CustomerUserId, assignment, cancellationToken);

        return new CreatedTripResponse(
            created.Id,
            created.TripNumber,
            created.Status,
            created.OrderId,
            created.OrderNumber,
            created.CustomerName,
            Route(created.Pickup.City, created.Destination.City),
            created.PlannedStart,
            created.PlannedEnd,
            new TripCargoResponse(created.Cargo.Type, created.Cargo.Description, created.Cargo.WeightKg, created.Cargo.UnitsCount),
            assignment is null ? null : new AssignedVehicleResponse(assignment.Vehicle.Id, assignment.Vehicle.Plate, assignment.Vehicle.Description),
            assignment is null ? null : new AssignedPersonResponse(assignment.Driver.UserId, assignment.Driver.FullName, assignment.Driver.Phone),
            assignment is null ? null : new AssignedPersonResponse(assignment.Mechanic.UserId, assignment.Mechanic.FullName, assignment.Mechanic.Phone),
            created.CoordinatorNote,
            created.CreatedAt,
            notified);
    }

    internal static string Route(string fromCity, string toCity) => $"{fromCity} → {toCity}";

    /// <summary>A ready order that no non-cancelled trip (draft included) holds yet.</summary>
    private async Task<TripReadyOrder?> FindReadyOrderAsync(string orderNumber, CancellationToken cancellationToken)
    {
        var order = await orders.GetTripReadyOrderAsync(orderNumber, cancellationToken);
        if (order is null)
        {
            return null;
        }

        var hasTrip = await db.Trips.AsNoTracking()
            .AnyAsync(t => t.OrderId == order.OrderId && t.Status != TripStatus.Cancelled, cancellationToken);
        return hasTrip ? null : order;
    }


    /// <summary>When each driver last finished a trip, and how many trips they have this (Sri Lankan) week.</summary>
    private async Task<Dictionary<Guid, DriverStats>> DriverStatsAsync(List<Guid> driverIds, CancellationToken cancellationToken)
    {
        if (driverIds.Count == 0)
        {
            return [];
        }

        var weekStart = LocalTime.WeekStart(clock.GetUtcNow());
        var weekEnd = weekStart.AddDays(7);

        var rows = await db.Trips.AsNoTracking()
            .Where(t => t.DriverUserId != null && driverIds.Contains(t.DriverUserId.Value))
            .GroupBy(t => t.DriverUserId!.Value)
            .Select(g => new
            {
                DriverUserId = g.Key,
                LastTripEndedAt = g.Max(t => t.CompletedAt),
                TripsThisWeek = g.Count(t =>
                    t.Status != TripStatus.Cancelled && t.PlannedStart >= weekStart && t.PlannedStart < weekEnd),
            })
            .ToListAsync(cancellationToken);

        return rows.ToDictionary(r => r.DriverUserId, r => new DriverStats(r.LastTripEndedAt, r.TripsThisWeek));
    }

    private static (DateTimeOffset Start, DateTimeOffset End) Window(
        TripReadyOrder order, DateTimeOffset? plannedStart, DateTimeOffset? plannedEnd) =>
        plannedStart is { } start && plannedEnd is { } end
            ? (start.ToUniversalTime(), end.ToUniversalTime())
            : Trip.DefaultWindow(order.PickupAt, order.DeliverBy);

    private static List<string> Conflicts(IReadOnlyList<Booking> booked, Func<Booking, bool> holds) =>
        booked.Where(holds).Select(b => b.TripNumber).ToList();

    private static void AddBooked(List<string> reasons, List<string> conflicts)
    {
        if (conflicts.Count > 0)
        {
            reasons.Add(Reasons.Booked);
        }
    }

    private static ReadyOrderResponse ToReadyOrderResponse(TripReadyOrder order)
    {
        var (start, end) = Trip.DefaultWindow(order.PickupAt, order.DeliverBy);
        return new ReadyOrderResponse(
            order.OrderId,
            order.OrderNumber,
            order.CustomerName,
            ToStopResponse(order.Pickup),
            ToStopResponse(order.Destination),
            order.PickupAt,
            order.DeliverBy,
            start,
            end,
            new TripCargoResponse(order.Cargo.Type, order.Cargo.Description, order.Cargo.WeightKg, order.Cargo.UnitsCount),
            order.DistanceKm,
            order.VehicleType,
            order.QuotedTotal);
    }

    private static TripStopResponse ToStopResponse(OrderStop stop) =>
        new(stop.Address, stop.City, stop.ContactName, stop.ContactPhone);

    private static TripOrder ToTripOrder(TripReadyOrder order) => new(
        order.OrderId,
        order.OrderNumber,
        order.CustomerName,
        new TripStop(order.Pickup.Address, order.Pickup.City, order.Pickup.ContactName, order.Pickup.ContactPhone),
        new TripStop(order.Destination.Address, order.Destination.City, order.Destination.ContactName, order.Destination.ContactPhone),
        order.PickupAt,
        order.DeliverBy,
        new TripCargo(order.Cargo.Type, order.Cargo.Description, order.Cargo.WeightKg, order.Cargo.UnitsCount,
            order.Cargo.UnitsDetail, order.Cargo.Handling, order.Cargo.Note),
        order.DistanceKm,
        order.VehicleType);

    private sealed record DriverStats(DateTimeOffset? LastTripEndedAt, int TripsThisWeek);
}
