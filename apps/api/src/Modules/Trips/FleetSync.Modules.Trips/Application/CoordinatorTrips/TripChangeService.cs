using FleetSync.Modules.Auth.Contracts;
using FleetSync.Modules.Orders.Contracts;
using FleetSync.Modules.Trips.Application.Availability;
using FleetSync.Modules.Trips.Application.Common;
using FleetSync.Modules.Trips.Domain;
using FleetSync.Modules.Trips.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace FleetSync.Modules.Trips.Application.CoordinatorTrips;

/// <summary>
/// The coordinator's changes to an existing trip (trips-availability-plan.md §7, slice 3): assign a draft or reassign
/// before the driver starts (<i>Manage Trip</i>), and cancel (<i>Cancel Trip</i>, DI-06). Each runs in one transaction
/// with the matching order change; notifications follow the commit.
/// </summary>
internal sealed class TripChangeService(
    TripsDbContext db,
    IOrdersForTrips orders,
    IStaffDirectory staff,
    AssignmentChecker checker,
    TripTransactions transactions,
    TripNotifier notifier,
    TripQueryService queries,
    TimeProvider clock)
{
    /// <summary>
    /// Assigns a draft (the order becomes <c>trip-scheduled</c>) or reassigns an assigned trip (a reason is required; the
    /// previous assignment is closed). New times reschedule the trip. Returns the updated details.
    /// </summary>
    public async Task<Result<TripDetailResponse>> AssignAsync(
        string tripNumber, AssignTripRequest request, Guid coordinatorUserId, CancellationToken cancellationToken)
    {
        var number = TripQueryService.NormalizeNumber(tripNumber);
        var current = await db.Trips.AsNoTracking().SingleOrDefaultAsync(t => t.TripNumber == number, cancellationToken);
        if (current is null)
        {
            return TripErrors.NotFound(tripNumber);
        }

        if (!current.CanBeChanged)
        {
            return TripErrors.InvalidTransition(current.TripNumber, current.Status, "reassigned");
        }

        if (current.Status == TripStatus.Assigned && string.IsNullOrWhiteSpace(request.Reason))
        {
            return TripErrors.ReasonRequired(current.TripNumber);
        }

        var (start, end) = request is { PlannedStart: { } s, PlannedEnd: { } e }
            ? (s.ToUniversalTime(), e.ToUniversalTime())
            : (current.PlannedStart, current.PlannedEnd);

        var checkedAssignment = await checker.CheckAsync(current.RequiredVehicleType, current.Cargo.WeightKg,
            request.VehicleId, request.DriverUserId, request.MechanicUserId, end, cancellationToken);
        if (!checkedAssignment.IsSuccess)
        {
            return checkedAssignment.Error;
        }

        var assignment = checkedAssignment.Value;

        var outcome = await transactions.RunAsync<Result<AssignOutcome>>(
            async transaction =>
            {
                var clash = await checker.LockAndFindClashAsync(assignment, start, end, current.Id, cancellationToken);
                if (clash is not null)
                {
                    return clash;
                }

                // Loaded again under the locks, tracked, with the history Assign needs.
                var trip = await db.Trips.Include(t => t.Assignments).SingleAsync(t => t.Id == current.Id, cancellationToken);
                if (!trip.CanBeChanged)
                {
                    return TripErrors.InvalidTransition(trip.TripNumber, trip.Status, "reassigned");
                }

                var wasDraft = trip.Status == TripStatus.Draft;
                var previousDriver = trip.DriverUserId;
                var previousMechanic = trip.MechanicUserId;
                var now = clock.GetUtcNow();

                if (start != trip.PlannedStart || end != trip.PlannedEnd)
                {
                    trip.Reschedule(start, end, coordinatorUserId, now);
                }

                trip.Assign(assignment.Vehicle.Id, assignment.Driver.UserId, assignment.Mechanic.UserId,
                    coordinatorUserId, wasDraft ? null : request.Reason, now);

                try
                {
                    await db.SaveChangesAsync(cancellationToken);
                }
                catch (DbUpdateConcurrencyException)
                {
                    return TripErrors.TripChanged(trip.TripNumber);
                }

                if (wasDraft)
                {
                    var scheduled = await orders.MarkTripScheduledAsync(
                        trip.OrderId, trip.Id, trip.TripNumber, coordinatorUserId, transaction, cancellationToken);
                    if (!scheduled.Succeeded)
                    {
                        return scheduled.ErrorCode == OrderErrorCodes.ConcurrentChange
                            ? TripErrors.ConcurrentChange(trip.OrderNumber)
                            : TripErrors.OrderNotReady(trip.OrderNumber);
                    }
                }

                return new AssignOutcome(trip, wasDraft, previousDriver, previousMechanic);
            },
            result => result.IsSuccess,
            cancellationToken);

        if (!outcome.IsSuccess)
        {
            return outcome.Error;
        }

        var done = outcome.Value;
        if (done.WasDraft)
        {
            var order = await orders.GetOrderFactsAsync(done.Trip.OrderId, cancellationToken);
            if (order is not null)
            {
                await notifier.NotifyAssignedAsync(done.Trip, order.CustomerUserId, assignment, cancellationToken);
            }
        }
        else
        {
            await notifier.NotifyReassignedAsync(done.Trip, assignment, done.PreviousDriver, done.PreviousMechanic,
                coordinatorUserId, request.Reason?.Trim(), cancellationToken);
        }

        return await queries.GetDetailAsync(done.Trip.TripNumber, cancellationToken);
    }

    /// <summary>
    /// Cancels the trip and its order (DI-06): allowed while draft, assigned, or in progress before the cargo is picked
    /// up. A paid order keeps <c>paid</c> and awaits the refund process (plan §6).
    /// </summary>
    public async Task<Result<TripCancellationResponse>> CancelAsync(
        string tripNumber, CancelTripRequest request, Guid coordinatorUserId, CancellationToken cancellationToken)
    {
        var number = TripQueryService.NormalizeNumber(tripNumber);
        var reason = request.Reason.Trim();

        var outcome = await transactions.RunAsync<Result<CancelOutcome>>(
            async transaction =>
            {
                var trip = await db.Trips.Include(t => t.Assignments).SingleOrDefaultAsync(t => t.TripNumber == number, cancellationToken);
                if (trip is null)
                {
                    return TripErrors.NotFound(tripNumber);
                }

                if (trip.CargoPickedUpAt is not null && trip.Status == TripStatus.InProgress)
                {
                    return TripErrors.CargoPickedUp(trip.TripNumber);
                }

                if (!trip.CanBeCancelled)
                {
                    return TripErrors.InvalidTransition(trip.TripNumber, trip.Status, "cancelled");
                }

                var status = trip.Status;
                var stage = trip.Stage;
                trip.Cancel(coordinatorUserId, reason, clock.GetUtcNow());

                try
                {
                    await db.SaveChangesAsync(cancellationToken);
                }
                catch (DbUpdateConcurrencyException)
                {
                    // E.g. the driver confirmed pickup at the same moment: exactly one of them wins (driver plan §5).
                    return TripErrors.TripChanged(trip.TripNumber);
                }

                var cancelled = await orders.MarkCancelledAsync(trip.OrderId, reason, coordinatorUserId, transaction, cancellationToken);
                if (!cancelled.Succeeded)
                {
                    return cancelled.ErrorCode == OrderErrorCodes.ConcurrentChange
                        ? TripErrors.ConcurrentChange(trip.OrderNumber)
                        : new TripError(
                            OrderErrorCodes.InvalidTransition,
                            StatusCodes.Status409Conflict,
                            "The order can't be cancelled",
                            $"{trip.OrderNumber} can no longer be cancelled, so {trip.TripNumber} was left as it was.");
                }

                return new CancelOutcome(trip, status, stage, cancelled.AwaitsRefund);
            },
            result => result.IsSuccess,
            cancellationToken);

        if (!outcome.IsSuccess)
        {
            return outcome.Error;
        }

        var (cancelledTrip, statusBefore, stageBefore, awaitsRefund) = outcome.Value;
        var order = await orders.GetOrderFactsAsync(cancelledTrip.OrderId, cancellationToken);
        var refund = awaitsRefund ? order?.QuotedTotal : null;
        var notified = await notifier.NotifyCancelledAsync(
            cancelledTrip, order?.CustomerUserId, awaitsRefund, refund, cancellationToken);

        var people = (await staff.FindUsersAsync(
                new[] { cancelledTrip.DriverUserId, cancelledTrip.MechanicUserId, coordinatorUserId }.OfType<Guid>().ToList(),
                cancellationToken))
            .ToDictionary(u => u.UserId, u => u.FullName);
        string? NameOf(Guid? id) => id is { } known ? people.GetValueOrDefault(known, TripQueryService.UnknownPerson) : null;

        var plate = cancelledTrip.VehicleId is { } vehicleId
            ? (await queries.PlateAsync(vehicleId, cancellationToken))
            : null;

        return new TripCancellationResponse(
            cancelledTrip.Id,
            cancelledTrip.TripNumber,
            cancelledTrip.OrderNumber,
            cancelledTrip.CustomerName,
            statusBefore,
            stageBefore,
            cancelledTrip.CancelledAt!.Value,
            new TripPersonRef(coordinatorUserId, people.GetValueOrDefault(coordinatorUserId, "Coordinator")),
            cancelledTrip.CancellationReason!,
            plate,
            NameOf(cancelledTrip.DriverUserId),
            NameOf(cancelledTrip.MechanicUserId),
            cancelledTrip.StartOdometerKm,
            awaitsRefund,
            refund,
            notified);
    }

    private sealed record AssignOutcome(Trip Trip, bool WasDraft, Guid? PreviousDriver, Guid? PreviousMechanic);

    private sealed record CancelOutcome(Trip Trip, TripStatus StatusBefore, TripStage StageBefore, bool AwaitsRefund);
}
