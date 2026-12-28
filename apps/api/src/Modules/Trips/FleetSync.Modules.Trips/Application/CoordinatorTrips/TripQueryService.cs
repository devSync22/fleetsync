using FleetSync.Modules.Auth.Contracts;
using FleetSync.Modules.Fleet.Contracts;
using FleetSync.Modules.Orders.Contracts;
using FleetSync.Modules.Trips.Application.Common;
using FleetSync.Modules.Trips.Domain;
using FleetSync.Modules.Trips.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FleetSync.Modules.Trips.Application.CoordinatorTrips;

/// <summary>
/// The coordinator's read side (trips-availability-plan.md §7, slice 3): the Trips table, "Needs attention" with the
/// latest driver updates, and the trip details. Names and plates come from Auth and Fleet through their contracts.
/// </summary>
internal sealed class TripQueryService(
    TripsDbContext db,
    IOrdersForTrips orders,
    IVehicleDirectory vehicles,
    IStaffDirectory staff,
    TimeProvider clock)
{
    /// <summary>Shown when an account can't be read (e.g. removed); never blocks the page.</summary>
    internal const string UnknownPerson = "Unknown user";

    private const int DriverUpdateCount = 10;

    public async Task<TripListResponse> ListAsync(TripListQuery query, CancellationToken cancellationToken)
    {
        var page = query.Page ?? 1;
        var pageSize = query.PageSize ?? TripListQuery.DefaultPageSize;
        var now = clock.GetUtcNow();
        var today = LocalTime.DayOf(now);

        var filtered = db.Trips.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = $"%{EscapeLike(query.Search.Trim())}%";
            filtered = filtered.Where(t =>
                EF.Functions.ILike(t.TripNumber, pattern, "\\")
                || EF.Functions.ILike(t.OrderNumber, pattern, "\\")
                || EF.Functions.ILike(t.CustomerName, pattern, "\\"));
        }

        if (query.Date is { } day)
        {
            var from = LocalTime.At(day, TimeOnly.MinValue);
            var to = LocalTime.At(day.AddDays(1), TimeOnly.MinValue);
            filtered = filtered.Where(t => t.PlannedStart >= from && t.PlannedStart < to);
        }

        var perStatus = await filtered
            .GroupBy(t => t.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Status, g => g.Count, cancellationToken);
        int Count(TripStatus status) => perStatus.GetValueOrDefault(status);
        var counts = new TripCounts(perStatus.Values.Sum(), Count(TripStatus.Draft), Count(TripStatus.Assigned),
            Count(TripStatus.InProgress), Count(TripStatus.Completed), Count(TripStatus.Cancelled));

        if (query.Status is { } statusText && TripListQuery.Statuses.TryGetValue(statusText, out var status))
        {
            filtered = filtered.Where(t => t.Status == status);
        }

        var total = await filtered.CountAsync(cancellationToken);
        var trips = await filtered
            .OrderByDescending(t => t.PlannedStart)
            .ThenByDescending(t => t.TripNumber)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        var names = await NamesAsync(trips.SelectMany(t => new[] { t.DriverUserId, t.MechanicUserId }), cancellationToken);
        var plates = await PlatesAsync(trips.Select(t => t.VehicleId), cancellationToken);

        var items = trips.Select(t => new TripListItemResponse(
                t.Id,
                t.TripNumber,
                t.OrderNumber,
                t.CustomerName,
                Route(t),
                t.Status,
                t.Stage,
                t.PlannedStart,
                t.PlannedEnd,
                t.VehicleId is { } v ? new TripVehicleRef(v, plates.GetValueOrDefault(v, "Unknown vehicle")) : null,
                Person(t.DriverUserId, names),
                Person(t.MechanicUserId, names),
                t.StartedAt,
                t.StartOdometerKm,
                t.CargoPickedUpAt,
                t.CompletedAt,
                NotStartedOnTime(t, now),
                EndOdometerMissing(t),
                t.Status == TripStatus.Completed && t.CompletedAt is { } done && LocalTime.DayOf(done) == today))
            .ToList();

        return new TripListResponse(items, page, pageSize, total, counts);
    }

    /// <summary>Assigned trips past their start, delivered trips without the end odometer, and the latest driver updates.</summary>
    public async Task<TripAttentionResponse> GetAttentionAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();

        var late = await db.Trips.AsNoTracking()
            .Where(t => t.Status == TripStatus.Assigned && t.PlannedStart < now)
            .OrderBy(t => t.PlannedStart)
            .ToListAsync(cancellationToken);
        var unfinished = await db.Trips.AsNoTracking()
            .Where(t => t.Status == TripStatus.InProgress && t.DeliveredAt != null)
            .OrderBy(t => t.DeliveredAt)
            .ToListAsync(cancellationToken);

        var updates = await (
                from e in db.TripEvents.AsNoTracking()
                join t in db.Trips.AsNoTracking() on e.TripId equals t.Id
                where e.Type == TripEventType.Started || e.Type == TripEventType.Completed
                // Driver updates only: a trip the coordinator marked completed isn't one.
                where e.ActorUserId == t.DriverUserId
                orderby e.OccurredAt descending
                select new { e.Type, e.OccurredAt, e.ActorUserId, e.Detail, t.TripNumber, t.Pickup.City, DestinationCity = t.Destination.City })
            .Take(DriverUpdateCount)
            .ToListAsync(cancellationToken);

        var names = await NamesAsync(
            late.Select(t => t.DriverUserId).Concat(unfinished.Select(t => t.DriverUserId)).Concat(updates.Select(u => u.ActorUserId)),
            cancellationToken);
        string Driver(Guid? id) => id is { } known ? names.GetValueOrDefault(known, UnknownPerson) : "The driver";

        var attention = late
            .Select(t => new AttentionItemResponse(
                "not-started",
                t.TripNumber,
                $"{t.TripNumber} hasn't started",
                $"{Driver(t.DriverUserId)} was due to start at {TripNotifier.Format(t.PlannedStart)} · {Route(t)}",
                t.PlannedStart))
            .Concat(unfinished.Select(t => new AttentionItemResponse(
                "odometer-missing",
                t.TripNumber,
                $"{t.TripNumber}: end odometer not entered",
                $"{Driver(t.DriverUserId)} delivered at {TripNotifier.Format(t.DeliveredAt!.Value)} but hasn't completed the trip",
                t.DeliveredAt!.Value)))
            .ToList();

        var driverUpdates = updates
            .Select(u => new DriverUpdateResponse(
                u.OccurredAt,
                Driver(u.ActorUserId),
                u.Type == TripEventType.Started ? "started" : "completed",
                u.TripNumber,
                $"{u.City} → {u.DestinationCity}{(u.Detail is null ? "" : $" · {u.Detail}")}"))
            .ToList();

        var today = LocalTime.DayOf(now);
        var todayStart = LocalTime.At(today, TimeOnly.MinValue);
        var completedToday = await db.Trips.AsNoTracking()
            .CountAsync(t => t.Status == TripStatus.Completed && t.CompletedAt >= todayStart && t.CompletedAt <= now,
                cancellationToken);

        return new TripAttentionResponse(attention, driverUpdates, completedToday);
    }

    public async Task<Result<TripDetailResponse>> GetDetailAsync(string tripNumber, CancellationToken cancellationToken)
    {
        var normalized = NormalizeNumber(tripNumber);
        var trip = await db.Trips.AsNoTracking()
            .Include(t => t.Assignments)
            .Include(t => t.Events)
            .AsSplitQuery()
            .SingleOrDefaultAsync(t => t.TripNumber == normalized, cancellationToken);
        if (trip is null)
        {
            return TripErrors.NotFound(tripNumber);
        }

        var order = await orders.GetOrderFactsAsync(trip.OrderId, cancellationToken);

        var userIds = new List<Guid?>
        {
            trip.DriverUserId, trip.MechanicUserId, trip.CreatedByUserId, trip.CancelledByUserId, trip.CompletedByUserId,
        };
        userIds.AddRange(trip.Assignments.SelectMany(a => new Guid?[] { a.DriverUserId, a.MechanicUserId, a.AssignedByUserId }));
        userIds.AddRange(trip.Events.Select(e => e.ActorUserId));
        var users = await UsersAsync(userIds, cancellationToken);
        string Name(Guid id) => users.TryGetValue(id, out var user) ? user.FullName : UnknownPerson;

        var vehicleList = await vehicles.FindVehiclesAsync(
            trip.Assignments.Select(a => a.VehicleId).Append(trip.VehicleId ?? Guid.Empty).Where(id => id != Guid.Empty).Distinct().ToList(),
            cancellationToken);
        var vehicleById = vehicleList.ToDictionary(v => v.Id);
        string Plate(Guid id) => vehicleById.TryGetValue(id, out var v) ? v.Plate : "Unknown vehicle";

        StaffDriver? driverDetails = trip.DriverUserId is { } driverId
            ? await staff.FindDriverAsync(driverId, cancellationToken)
            : null;

        return new TripDetailResponse(
            trip.Id,
            trip.TripNumber,
            trip.Status,
            trip.Stage,
            new TripOrderResponse(
                trip.OrderId, trip.OrderNumber, trip.CustomerName, order?.ContactName, order?.ContactPhone,
                order?.ContactEmail, order?.Status, order?.PaymentStatus, order?.QuotedTotal),
            Route(trip),
            new TripStopResponse(trip.Pickup.Address, trip.Pickup.City, trip.Pickup.ContactName, trip.Pickup.ContactPhone),
            new TripStopResponse(trip.Destination.Address, trip.Destination.City, trip.Destination.ContactName, trip.Destination.ContactPhone),
            trip.DeliverBy,
            new TripCargoDetailResponse(trip.Cargo.Type, trip.Cargo.Description, trip.Cargo.WeightKg, trip.Cargo.UnitsCount,
                trip.Cargo.UnitsDetail, trip.Cargo.Handling, trip.Cargo.Note),
            trip.DistanceKm,
            trip.RequiredVehicleType,
            trip.PlannedStart,
            trip.PlannedEnd,
            trip.VehicleId is { } vehicleId
                ? vehicleById.TryGetValue(vehicleId, out var vehicle)
                    ? new TripVehicleResponse(vehicle.Id, vehicle.Plate, vehicle.Description, vehicle.VehicleType)
                    : new TripVehicleResponse(vehicleId, "Unknown vehicle", "", trip.RequiredVehicleType)
                : null,
            trip.DriverUserId is { } d
                ? new TripDriverResponse(d, Name(d), users.GetValueOrDefault(d)?.Phone, driverDetails?.LicenceClass)
                : null,
            trip.MechanicUserId is { } m
                ? new TripMechanicResponse(m, Name(m), users.GetValueOrDefault(m)?.Phone)
                : null,
            trip.CoordinatorNote is { } note ? new TripNoteResponse(note, Name(trip.CreatedByUserId)) : null,
            new TripPersonRef(trip.CreatedByUserId, Name(trip.CreatedByUserId)),
            trip.CreatedAt,
            new TripProgressResponse(trip.StartedAt, trip.StartOdometerKm, trip.CargoPickedUpAt, trip.PickupHandedOverBy,
                trip.PickupCargoCondition, trip.PickupSealNumber, trip.DeliveredAt, trip.CompletedAt, trip.EndOdometerKm),
            trip is { CancelledAt: { } cancelledAt, CancelledByUserId: { } cancelledBy }
                ? new TripCancellationInfo(cancelledAt, new TripPersonRef(cancelledBy, Name(cancelledBy)), trip.CancellationReason ?? "")
                : null,
            trip is { CompletionReason: { } completionReason, CompletedAt: { } completedAt, CompletedByUserId: { } completedBy }
                ? new TripMarkedCompletedInfo(completedAt, new TripPersonRef(completedBy, Name(completedBy)), completionReason)
                : null,
            trip.CanBeChanged,
            trip.CanBeCancelled,
            trip.CanBeMarkedCompleted,
            trip.Assignments
                .OrderBy(a => a.AssignedAt)
                .Select(a => new TripAssignmentResponse(
                    new TripVehicleRef(a.VehicleId, Plate(a.VehicleId)),
                    new TripPersonRef(a.DriverUserId, Name(a.DriverUserId)),
                    new TripPersonRef(a.MechanicUserId, Name(a.MechanicUserId)),
                    new TripPersonRef(a.AssignedByUserId, Name(a.AssignedByUserId)),
                    a.AssignedAt,
                    a.EndedAt,
                    a.Reason))
                .ToList(),
            trip.Events
                .OrderByDescending(e => e.OccurredAt)
                .ThenByDescending(e => LifecycleRank(e.Type))
                .Select(e => new TripActivityResponse(e.Type, e.OccurredAt, e.ActorUserId is { } a ? Name(a) : null, e.Detail))
                .ToList());
    }

    public async Task<string?> PlateAsync(Guid vehicleId, CancellationToken cancellationToken) =>
        (await vehicles.FindVehicleAsync(vehicleId, cancellationToken))?.Plate;

    /// <summary>
    /// Order of steps that can share one instant (create + assign, reschedule + reassign). Event ids made in the same
    /// millisecond aren't ordered, so the activity list breaks ties with this.
    /// </summary>
    internal static int LifecycleRank(TripEventType type) => type switch
    {
        TripEventType.Created => 0,
        TripEventType.Rescheduled => 1,
        TripEventType.Assigned => 2,
        TripEventType.Reassigned => 3,
        TripEventType.Started => 4,
        TripEventType.PickedUp => 5,
        TripEventType.Delivered => 6,
        TripEventType.Completed => 7,
        TripEventType.Cancelled => 8,
        _ => 9,
    };

    /// <summary>"trp-2301" finds "TRP-2301".</summary>
    internal static string NormalizeNumber(string tripNumber) => tripNumber.Trim().ToUpperInvariant();

    internal static string Route(Trip trip) => TripCreationService.Route(trip.Pickup.City, trip.Destination.City);

    internal static bool NotStartedOnTime(Trip trip, DateTimeOffset now) =>
        trip.Status == TripStatus.Assigned && trip.PlannedStart < now;

    internal static bool EndOdometerMissing(Trip trip) =>
        trip.Status == TripStatus.InProgress && trip.DeliveredAt is not null;

    private static TripPersonRef? Person(Guid? userId, IReadOnlyDictionary<Guid, string> names) =>
        userId is { } id ? new TripPersonRef(id, names.GetValueOrDefault(id, UnknownPerson)) : null;

    private async Task<Dictionary<Guid, UserSummary>> UsersAsync(IEnumerable<Guid?> userIds, CancellationToken cancellationToken)
    {
        var ids = userIds.OfType<Guid>().Distinct().ToList();
        var users = await staff.FindUsersAsync(ids, cancellationToken);
        return users.ToDictionary(u => u.UserId);
    }

    private async Task<Dictionary<Guid, string>> NamesAsync(IEnumerable<Guid?> userIds, CancellationToken cancellationToken) =>
        (await UsersAsync(userIds, cancellationToken)).ToDictionary(u => u.Key, u => u.Value.FullName);

    private async Task<Dictionary<Guid, string>> PlatesAsync(IEnumerable<Guid?> vehicleIds, CancellationToken cancellationToken)
    {
        var ids = vehicleIds.OfType<Guid>().Distinct().ToList();
        var found = await vehicles.FindVehiclesAsync(ids, cancellationToken);
        return found.ToDictionary(v => v.Id, v => v.Plate);
    }

    /// <summary>Makes % and _ in the search text literal for ILIKE.</summary>
    private static string EscapeLike(string text) =>
        text.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);
}
