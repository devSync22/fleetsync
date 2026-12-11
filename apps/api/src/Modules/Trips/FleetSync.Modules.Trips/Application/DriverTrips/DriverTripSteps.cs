using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using FleetSync.Modules.Fleet.Contracts;
using FleetSync.Modules.Notifications.Contracts;
using FleetSync.Modules.Orders.Contracts;
using FleetSync.Modules.Trips.Application.Common;
using FleetSync.Modules.Trips.Contracts;
using FleetSync.Modules.Trips.Domain;
using FleetSync.Modules.Trips.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace FleetSync.Modules.Trips.Application.DriverTrips;

/// <summary>
/// The driver's trip steps (trips-driver-module-plan.md §4, KAN-310): start with the starting odometer, cargo pickup,
/// and complete with the ending odometer. Each step:
/// <list type="number">
/// <item>finds the trip among the driver's own (another driver's trip is 404);</item>
/// <item>returns the current trip when the step was already done (a retry is not an error and adds no rows);</item>
/// <item>checks the state machine (<see cref="Trip.Allows"/>) and the step's own rules;</item>
/// <item>saves the trip, the odometer reading and the order change in one transaction;</item>
/// <item>after the commit, tells the coordinator and publishes the trip event (failures are logged, never thrown).</item>
/// </list>
/// </summary>
internal sealed partial class DriverTripSteps(
    TripsDbContext db,
    IVehicleDirectory vehicles,
    IOdometerRecorder odometer,
    IOrdersForTrips orders,
    TripTransactions transactions,
    DriverTripQueries queries,
    INotificationSender notifications,
    TripEventPublisher events,
    IOptions<TripsOptions> options,
    IHostEnvironment environment,
    TimeProvider clock,
    ILogger<DriverTripSteps> logger)
{
    /// <summary>Order numbers of the Development sample trips (DevDriverTripsSeeder): no real order exists behind them.</summary>
    internal const string SampleOrderPrefix = "ORD-SAMPLE-";

    /// <summary>The trip row changed under us (xmin): the step is retried once, which usually finds it already done.</summary>
    private static readonly TripError Raced = new(
        TripErrorCodes.ConcurrentChange, StatusCodes.Status409Conflict, "The trip changed",
        "The trip was changed at the same moment. Reload it and try again.");

    private int MaxJumpKm => options.Value.MaxOdometerJumpKm;

    public Task<Result<DriverTripResponse>> StartAsync(
        Guid driverUserId, string tripNumber, int startOdometerKm, CancellationToken cancellationToken) =>
        RunAsync(
            driverUserId, tripNumber, DriverStep.Start,
            repeat: trip => trip.StartOdometerKm == startOdometerKm
                ? null
                : DriverStepErrors.AlreadyDone(trip, $"{trip.TripNumber} already started at {Km(trip.StartOdometerKm)}."),
            check: async trip =>
            {
                if (LocalTime.DayOf(trip.PlannedStart) != LocalTime.DayOf(clock.GetUtcNow()))
                {
                    return DriverStepErrors.NotToday(trip);
                }

                var vehicle = await vehicles.FindVehicleAsync(trip.VehicleId!.Value, cancellationToken);
                if (vehicle is null)
                {
                    return TripErrors.VehicleNotFound(trip.VehicleId.Value);
                }

                return startOdometerKm < vehicle.CurrentOdometerKm
                    ? DriverStepErrors.OdometerBelowLast(vehicle.CurrentOdometerKm)
                    : startOdometerKm - vehicle.CurrentOdometerKm > MaxJumpKm
                        ? DriverStepErrors.JumpTooLarge(vehicle.CurrentOdometerKm, MaxJumpKm, "the vehicle's last reading")
                        : null;
            },
            change: (trip, now) => trip.Start(driverUserId, startOdometerKm, now),
            sideEffects: async (trip, transaction) =>
                await RecordOdometerAsync(trip, startOdometerKm, OdometerSource.TripStart, transaction, cancellationToken)
                ?? await MoveOrderAsync(trip, transaction, orders.MarkInProgressAsync, cancellationToken),
            cancellationToken);

    public Task<Result<DriverTripResponse>> PickupAsync(
        Guid driverUserId, string tripNumber, PickupTripForm form, CancellationToken cancellationToken) =>
        RunAsync(
            driverUserId, tripNumber, DriverStep.Pickup,
            repeat: _ => null,
            check: _ => Task.FromResult<TripError?>(null),
            change: (trip, now) => trip.RecordPickup(
                driverUserId, form.HandedOverBy!, PickupTripForm.Conditions[form.CargoCondition!], form.SealNumber, now),
            sideEffects: (_, _) => Task.FromResult<TripError?>(null),
            cancellationToken);

    public Task<Result<DriverTripResponse>> CompleteAsync(
        Guid driverUserId, string tripNumber, int endOdometerKm, CancellationToken cancellationToken) =>
        RunAsync(
            driverUserId, tripNumber, DriverStep.Complete,
            repeat: trip => trip.EndOdometerKm == endOdometerKm
                ? null
                : DriverStepErrors.AlreadyDone(trip, $"{trip.TripNumber} was already completed at {Km(trip.EndOdometerKm)}."),
            check: trip =>
            {
                var startKm = trip.StartOdometerKm!.Value;
                return Task.FromResult(
                    endOdometerKm <= startKm ? DriverStepErrors.OdometerNotAboveStart(startKm)
                    : endOdometerKm - startKm > MaxJumpKm ? DriverStepErrors.JumpTooLarge(startKm, MaxJumpKm, "the starting reading")
                    : null);
            },
            change: (trip, now) => trip.Complete(driverUserId, endOdometerKm, now),
            sideEffects: async (trip, transaction) =>
                await RecordOdometerAsync(trip, endOdometerKm, OdometerSource.TripEnd, transaction, cancellationToken)
                ?? await MoveOrderAsync(trip, transaction, orders.MarkCompletedAsync, cancellationToken),
            cancellationToken);

    private async Task<Result<DriverTripResponse>> RunAsync(
        Guid driverUserId,
        string tripNumber,
        DriverStep step,
        Func<Trip, TripError?> repeat,
        Func<Trip, Task<TripError?>> check,
        Action<Trip, DateTimeOffset> change,
        Func<Trip, DbTransaction, Task<TripError?>> sideEffects,
        CancellationToken cancellationToken,
        bool retried = false)
    {
        var trip = await db.Trips.FirstOrDefaultAsync(
            t => t.TripNumber == tripNumber && t.DriverUserId == driverUserId, cancellationToken);
        if (trip is null)
        {
            return DriverTripErrors.NotFound(tripNumber);
        }

        if (trip.Status == TripStatus.Cancelled)
        {
            return DriverStepErrors.Cancelled(trip);
        }

        // Idempotent: the step's timestamp is already set, so nothing is saved again (no second reading, no event).
        if (trip.HasDone(step))
        {
            return repeat(trip) is { } mismatch
                ? mismatch
                : await queries.GetTripAsync(driverUserId, tripNumber, cancellationToken);
        }

        if (!trip.Allows(step))
        {
            return DriverStepErrors.InvalidStep(trip, step);
        }

        if (await check(trip) is { } error)
        {
            return error;
        }

        var outcome = await transactions.RunAsync<TripError?>(
            async transaction =>
            {
                change(trip, clock.GetUtcNow());
                try
                {
                    // The trip first: its xmin check stops a second identical request before it records a reading.
                    await db.SaveChangesAsync(cancellationToken);
                }
                catch (DbUpdateConcurrencyException)
                {
                    return Raced;
                }

                return await sideEffects(trip, transaction);
            },
            failure => failure is null,
            cancellationToken);

        if (ReferenceEquals(outcome, Raced) && !retried)
        {
            return await RunAsync(driverUserId, tripNumber, step, repeat, check, change, sideEffects, cancellationToken,
                retried: true);
        }

        if (outcome is not null)
        {
            return outcome;
        }

        await NotifyCoordinatorAsync(trip, step, cancellationToken);
        await PublishAsync(trip, step, cancellationToken);
        return await queries.GetTripAsync(driverUserId, tripNumber, cancellationToken);
    }

    private async Task<TripError?> RecordOdometerAsync(
        Trip trip, int valueKm, OdometerSource source, DbTransaction transaction, CancellationToken cancellationToken)
    {
        var result = await odometer.RecordOdometerReadingAsync(
            new RecordOdometerReading(trip.VehicleId!.Value, valueKm, source, trip.DriverUserId!.Value),
            transaction, cancellationToken);
        return result.Succeeded ? null
            : result.ErrorCode == FleetErrorCodes.OdometerBelowLast ? DriverStepErrors.OdometerBelowLast(result.CurrentOdometerKm)
            : result.ErrorCode == FleetErrorCodes.VehicleNotFound ? TripErrors.VehicleNotFound(trip.VehicleId.Value)
            : Raced with { Detail = "Another odometer reading was saved for this vehicle just now. Reload the trip and try again." };
    }

    private async Task<TripError?> MoveOrderAsync(
        Trip trip,
        DbTransaction transaction,
        Func<Guid, Guid, DbTransaction, CancellationToken, Task<OrderTripResult>> move,
        CancellationToken cancellationToken)
    {
        // shortcut: the Development sample trips have no order, so the order isn't moved; remove when the dev seeder
        // creates trips for real orders (trip ↔ order integration, KAN-294).
        if (environment.IsDevelopment() && trip.OrderNumber.StartsWith(SampleOrderPrefix, StringComparison.Ordinal))
        {
            return null;
        }

        var result = await move(trip.OrderId, trip.DriverUserId!.Value, transaction, cancellationToken);
        return result.Succeeded ? null
            : result.ErrorCode == OrderErrorCodes.ConcurrentChange ? TripErrors.ConcurrentChange(trip.OrderNumber)
            : DriverStepErrors.OrderOutOfStep(trip, result.ErrorCode);
    }

    /// <summary>In-app notification to the trip's coordinator (web). Never throws: the step is already saved.</summary>
    private async Task NotifyCoordinatorAsync(Trip trip, DriverStep step, CancellationToken cancellationToken)
    {
        var (title, body) = step switch
        {
            DriverStep.Start => ($"Trip started · {trip.TripNumber}",
                $"The driver started {trip.Pickup.City} → {trip.Destination.City} at {Km(trip.StartOdometerKm)}."),
            DriverStep.Pickup => ($"Cargo picked up · {trip.TripNumber}",
                $"{trip.OrderNumber} is loaded, handed over by {trip.PickupHandedOverBy}."),
            _ => ($"Trip completed · {trip.TripNumber}",
                $"{trip.OrderNumber} delivered in {trip.Destination.City}; ended at {Km(trip.EndOdometerKm)} " +
                $"({Km(trip.EndOdometerKm - trip.StartOdometerKm)} driven)."),
        };

        try
        {
            await notifications.SendAsync(
                new NotificationRequest(
                    [trip.CreatedByUserId],
                    NotificationType.TripUpdated,
                    title,
                    body,
                    new NotificationData(trip.Id, trip.TripNumber, trip.OrderId, trip.OrderNumber),
                    NotificationChannels.InApp),
                cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogNotificationFailed(exception, trip.TripNumber, step);
        }
    }

    /// <summary>
    /// Trip events for other modules. <see cref="TripCompleted"/> is where proof of delivery (KAN-318) and the
    /// completion email hook in, as handlers, without changing this flow.
    /// </summary>
    private Task PublishAsync(Trip trip, DriverStep step, CancellationToken cancellationToken)
    {
        var driver = trip.DriverUserId!.Value;
        return step switch
        {
            DriverStep.Start => events.PublishAsync(
                new TripStarted(trip.Id, trip.TripNumber, trip.OrderId, trip.OrderNumber, driver, trip.MechanicUserId,
                    trip.StartedAt!.Value), cancellationToken),
            DriverStep.Pickup => events.PublishAsync(
                new CargoPickedUp(trip.Id, trip.TripNumber, trip.OrderId, trip.OrderNumber, driver, trip.MechanicUserId,
                    trip.CargoPickedUpAt!.Value), cancellationToken),
            _ => events.PublishAsync(
                new TripCompleted(trip.Id, trip.TripNumber, trip.OrderId, trip.OrderNumber, driver, trip.MechanicUserId,
                    trip.CompletedAt!.Value), cancellationToken),
        };
    }

    private static string Km(int? km) => $"{(km ?? 0).ToString("N0", CultureInfo.InvariantCulture)} km";

    [LoggerMessage(Level = LogLevel.Error,
        Message = "Could not notify the coordinator of {TripNumber} ({Step}); the step is saved.")]
    private partial void LogNotificationFailed(Exception exception, string tripNumber, DriverStep step);
}

/// <summary>The errors of the driver's steps (driver plan §5).</summary>
internal static class DriverStepErrors
{
    public static TripError Cancelled(Trip trip) => new(
        TripErrorCodes.Cancelled, StatusCodes.Status409Conflict, "Trip cancelled",
        $"The coordinator cancelled {trip.TripNumber}.");

    public static TripError InvalidStep(Trip trip, DriverStep step) => new(
        TripErrorCodes.InvalidStep, StatusCodes.Status409Conflict, "Not the next step",
        step switch
        {
            DriverStep.Start => $"{trip.TripNumber} isn't ready to start.",
            DriverStep.Pickup => $"Start {trip.TripNumber} before confirming the cargo pickup.",
            _ => $"Confirm the cargo pickup of {trip.TripNumber} before completing it.",
        },
        Stage(trip));

    /// <summary>A repeat of a step that already happened, but with different data (another odometer reading).</summary>
    public static TripError AlreadyDone(Trip trip, string detail) => new(
        TripErrorCodes.InvalidStep, StatusCodes.Status409Conflict, "Step already done", detail, Stage(trip));

    public static TripError NotToday(Trip trip) => new(
        TripErrorCodes.NotToday, StatusCodes.Status409Conflict, "Not scheduled for today",
        $"{trip.TripNumber} is scheduled for {LocalTime.DayOf(trip.PlannedStart):d MMM yyyy}; start it on that day.");

    public static TripError OdometerBelowLast(int lastKm) => new(
        TripErrorCodes.OdometerBelowLast, StatusCodes.Status400BadRequest, "Odometer reading too low",
        $"The reading must be at least {lastKm.ToString("N0", CultureInfo.InvariantCulture)} km, the vehicle's last recorded reading.",
        new Dictionary<string, object?> { ["lastOdometerKm"] = lastKm });

    public static TripError OdometerNotAboveStart(int startKm) => new(
        TripErrorCodes.OdometerNotAboveStart, StatusCodes.Status400BadRequest, "Odometer reading too low",
        $"The ending reading must be more than {startKm.ToString("N0", CultureInfo.InvariantCulture)} km, the starting reading.",
        new Dictionary<string, object?> { ["startOdometerKm"] = startKm });

    public static TripError JumpTooLarge(int fromKm, int maxJumpKm, string from) => new(
        TripErrorCodes.OdometerJumpTooLarge, StatusCodes.Status400BadRequest, "Odometer reading too high",
        $"The reading is more than {maxJumpKm.ToString("N0", CultureInfo.InvariantCulture)} km above {from} " +
        $"({fromKm.ToString("N0", CultureInfo.InvariantCulture)} km). Check the digits.",
        new Dictionary<string, object?> { ["fromOdometerKm"] = fromKm, ["maxJumpKm"] = maxJumpKm });

    /// <summary>The order refused the matching change (e.g. it isn't trip-scheduled). Rare: Orders' code is passed on.</summary>
    public static TripError OrderOutOfStep(Trip trip, string? orderErrorCode) => new(
        orderErrorCode ?? OrderErrorCodes.InvalidTransition, StatusCodes.Status409Conflict, "Order can't follow the trip",
        $"{trip.OrderNumber} couldn't be updated with {trip.TripNumber}. Ask the coordinator to check the order.");

    private static Dictionary<string, object?> Stage(Trip trip) => new()
    {
        ["status"] = JsonNamingPolicy.KebabCaseLower.ConvertName(trip.Status.ToString()),
        ["stage"] = JsonNamingPolicy.KebabCaseLower.ConvertName(trip.Stage.ToString()),
    };
}
