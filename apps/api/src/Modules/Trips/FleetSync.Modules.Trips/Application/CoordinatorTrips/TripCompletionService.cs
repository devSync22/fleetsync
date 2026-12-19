using System.Data.Common;
using FleetSync.Application.Drafts;
using FleetSync.Modules.Fleet.Contracts;
using FleetSync.Modules.Orders.Contracts;
using FleetSync.Modules.Trips.Application.Common;
using FleetSync.Modules.Trips.Application.DriverTrips;
using FleetSync.Modules.Trips.Domain;
using FleetSync.Modules.Trips.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace FleetSync.Modules.Trips.Application.CoordinatorTrips;

/// <summary>
/// Mark completed (KAN-294): the coordinator closes a trip for the driver, e.g. when the driver's phone died after the
/// delivery. The rules are the driver's (<see cref="DriverTripSteps.CompleteAsync"/>): in progress, after the proof of
/// delivery, an ending odometer above the start and within the jump limit. A reason is required. The trip, the odometer
/// reading and the order change are saved in one transaction; the driver is told after the commit.
/// </summary>
internal sealed class TripCompletionService(
    TripsDbContext db,
    IOdometerRecorder odometer,
    IOrdersForTrips orders,
    TripTransactions transactions,
    TripNotifier notifier,
    TripQueryService queries,
    IOptions<TripsOptions> options,
    IOptions<DraftsOptions> drafts,
    TimeProvider clock)
{
    public async Task<Result<TripDetailResponse>> MarkCompletedAsync(
        string tripNumber, MarkTripCompletedRequest request, Guid coordinatorUserId, CancellationToken cancellationToken)
    {
        var number = TripQueryService.NormalizeNumber(tripNumber);
        var endKm = request.EndOdometerKm!.Value; // checked by the validator
        var reason = request.Reason.Trim();

        var outcome = await transactions.RunAsync<Result<Trip>>(
            async transaction =>
            {
                var trip = await db.Trips.SingleOrDefaultAsync(t => t.TripNumber == number, cancellationToken);
                if (trip is null)
                {
                    return TripErrors.NotFound(tripNumber);
                }

                if (Check(trip, endKm) is { } error)
                {
                    return error;
                }

                trip.MarkCompleted(coordinatorUserId, endKm, reason, clock.GetUtcNow());
                try
                {
                    await db.SaveChangesAsync(cancellationToken);
                }
                catch (DbUpdateConcurrencyException)
                {
                    // E.g. the driver completed it at the same moment: exactly one of them wins.
                    return TripErrors.TripChanged(trip.TripNumber);
                }

                var failed = await RecordOdometerAsync(trip, endKm, coordinatorUserId, transaction, cancellationToken)
                    ?? await CompleteOrderAsync(trip, coordinatorUserId, transaction, cancellationToken);
                return failed is null ? trip : failed;
            },
            result => result.IsSuccess,
            cancellationToken);

        if (!outcome.IsSuccess)
        {
            return outcome.Error;
        }

        await notifier.NotifyMarkedCompletedAsync(outcome.Value, coordinatorUserId, cancellationToken);
        return await queries.GetDetailAsync(outcome.Value.TripNumber, cancellationToken);
    }

    private TripError? Check(Trip trip, int endKm)
    {
        if (trip.Status == TripStatus.InProgress && trip.Stage != TripStage.Delivered)
        {
            return MarkCompletedErrors.ProofOfDeliveryRequired(trip.TripNumber);
        }

        if (!trip.CanBeMarkedCompleted)
        {
            return TripErrors.InvalidTransition(trip.TripNumber, trip.Status, "marked completed");
        }

        var startKm = trip.StartOdometerKm!.Value;
        var maxJumpKm = options.Value.MaxOdometerJumpKm;
        return endKm <= startKm ? DriverStepErrors.OdometerNotAboveStart(startKm)
            : endKm - startKm > maxJumpKm ? DriverStepErrors.JumpTooLarge(startKm, maxJumpKm, "the starting reading")
            : null;
    }

    private async Task<TripError?> RecordOdometerAsync(
        Trip trip, int endKm, Guid coordinatorUserId, System.Data.Common.DbTransaction transaction,
        CancellationToken cancellationToken)
    {
        var result = await odometer.RecordOdometerReadingAsync(
            new RecordOdometerReading(trip.VehicleId!.Value, endKm, OdometerSource.TripEnd, coordinatorUserId),
            transaction, cancellationToken);
        return result.Succeeded ? null
            : result.ErrorCode == FleetErrorCodes.OdometerBelowLast ? DriverStepErrors.OdometerBelowLast(result.CurrentOdometerKm)
            : result.ErrorCode == FleetErrorCodes.VehicleNotFound ? TripErrors.VehicleNotFound(trip.VehicleId.Value)
            : TripErrors.TripChanged(trip.TripNumber);
    }

    private async Task<TripError?> CompleteOrderAsync(
        Trip trip, Guid coordinatorUserId, System.Data.Common.DbTransaction transaction, CancellationToken cancellationToken)
    {
        // shortcut: the sample trips have no order behind them (same rule as DriverTripSteps.MoveOrderAsync, DI-42).
        if (drafts.Value.Enabled && trip.OrderNumber.StartsWith(DriverTripSteps.SampleOrderPrefix, StringComparison.Ordinal))
        {
            return null;
        }

        var result = await orders.MarkCompletedAsync(trip.OrderId, coordinatorUserId, transaction, cancellationToken);
        return result.Succeeded ? null
            : result.ErrorCode == OrderErrorCodes.ConcurrentChange ? TripErrors.ConcurrentChange(trip.OrderNumber)
            : new TripError(result.ErrorCode ?? OrderErrorCodes.InvalidTransition, StatusCodes.Status409Conflict,
                "The order can't be completed",
                $"{trip.OrderNumber} couldn't be marked completed, so {trip.TripNumber} was left as it was.");
    }
}

internal static class MarkCompletedErrors
{
    public static TripError ProofOfDeliveryRequired(string tripNumber) => new(
        TripErrorCodes.ProofOfDeliveryRequired,
        StatusCodes.Status409Conflict,
        "Proof of delivery needed",
        $"The driver hasn't sent the proof of delivery for {tripNumber} yet, so it can't be marked completed.");
}
