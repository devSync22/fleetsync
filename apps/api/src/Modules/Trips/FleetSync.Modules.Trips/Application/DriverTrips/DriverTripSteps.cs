using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using FleetSync.Application.Drafts;
using FleetSync.Modules.Fleet.Contracts;
using FleetSync.Modules.Notifications.Contracts;
using FleetSync.Modules.Orders.Contracts;
using FleetSync.Modules.Trips.Application.Common;
using FleetSync.Modules.Trips.Application.ProofsOfDelivery;
using FleetSync.Modules.Trips.Contracts;
using FleetSync.Modules.Trips.Domain;
using FleetSync.Modules.Trips.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace FleetSync.Modules.Trips.Application.DriverTrips;

/// <summary>
/// The driver's trip steps (trips-driver-module-plan.md §4): start with the starting odometer, cargo pickup (KAN-310),
/// proof of delivery (KAN-317/318) and complete with the ending odometer. Each step:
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
    ProofOfDeliveryQueries proofs,
    ITripEvidenceStore evidence,
    INotificationSender notifications,
    TripEventPublisher events,
    IOptions<TripsOptions> options,
    IOptions<DraftsOptions> drafts,
    TimeProvider clock,
    ILogger<DriverTripSteps> logger)
{
    /// <summary>Order numbers of the sample trips (DevDriverTripsSeeder): no real order exists behind them.</summary>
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
            current: () => queries.GetTripAsync(driverUserId, tripNumber, cancellationToken),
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
            current: () => queries.GetTripAsync(driverUserId, tripNumber, cancellationToken),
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
            current: () => queries.GetTripAsync(driverUserId, tripNumber, cancellationToken),
            cancellationToken);

    /// <summary>
    /// Proof of delivery (plan §4): stage picked-up only, once per trip (a second one is 409, not a repeat). Photos are
    /// checked before anything is stored, saved just before the transaction, and deleted again if it fails.
    /// </summary>
    public async Task<Result<ProofOfDeliveryResponse>> SubmitProofOfDeliveryAsync(
        Guid driverUserId, string tripNumber, ProofOfDeliveryForm form, IReadOnlyList<UploadedPhoto> photos,
        CancellationToken cancellationToken)
    {
        // Never pretend: without real storage nothing is accepted (DI-44).
        if (!evidence.IsAvailable)
        {
            return ProofOfDeliveryErrors.StorageUnavailable;
        }

        if (photos.Count > ProofOfDelivery.MaxPhotos)
        {
            return ProofOfDeliveryErrors.TooManyPhotos(photos.Count);
        }

        var checkedPhotos = new List<(UploadedPhoto Photo, string ContentType, string Extension)>();
        foreach (var photo in photos)
        {
            if (photo.Length is 0 or > EvidencePhotos.MaxBytes)
            {
                return ProofOfDeliveryErrors.InvalidPhoto($"{photo.FileName} must be between 1 byte and 5 MB.");
            }

            await using var stream = photo.OpenReadStream();
            if (await EvidencePhotos.DetectAsync(stream, cancellationToken) is not { } type)
            {
                return ProofOfDeliveryErrors.InvalidPhoto($"{photo.FileName} isn't a JPEG, PNG or WebP image.");
            }

            checkedPhotos.Add((photo, type.ContentType, type.Extension));
        }

        SignatureJson.TryParse(form.Signature, out var signature, out _); // already validated by the endpoint filter
        List<EvidenceFile>? stored = null;

        var result = await RunAsync(
            driverUserId, tripNumber, DriverStep.Deliver,
            repeat: trip => ProofOfDeliveryErrors.AlreadySubmitted(trip),
            check: async _ =>
            {
                // Once, even if the step is retried after a race.
                stored ??= await StorePhotosAsync(checkedPhotos, cancellationToken);
                return null;
            },
            change: (trip, now) => db.ProofsOfDelivery.Add(ProofOfDelivery.Submit(
                trip, driverUserId, form.RecipientName!, ProofOfDeliveryForm.Conditions[form.CargoCondition!],
                form.Notes, signature, stored!, now)),
            sideEffects: (_, _) => Task.FromResult<TripError?>(null),
            current: () => proofs.GetAsync(tripNumber, driverUserId, cancellationToken),
            cancellationToken);

        if (!result.IsSuccess && stored is not null)
        {
            foreach (var file in stored)
            {
                await evidence.DeleteAsync(file.StorageKey, CancellationToken.None);
            }
        }

        return result;
    }

    private async Task<List<EvidenceFile>> StorePhotosAsync(
        List<(UploadedPhoto Photo, string ContentType, string Extension)> photos, CancellationToken cancellationToken)
    {
        var stored = new List<EvidenceFile>();
        foreach (var (photo, contentType, extension) in photos)
        {
            await using var stream = photo.OpenReadStream();
            var key = await evidence.SaveAsync(stream, extension, cancellationToken);
            stored.Add(new EvidenceFile(key, EvidencePhotos.CleanFileName(photo.FileName, extension), contentType, photo.Length));
        }

        return stored;
    }

    private async Task<Result<T>> RunAsync<T>(
        Guid driverUserId,
        string tripNumber,
        DriverStep step,
        Func<Trip, TripError?> repeat,
        Func<Trip, Task<TripError?>> check,
        Action<Trip, DateTimeOffset> change,
        Func<Trip, DbTransaction, Task<TripError?>> sideEffects,
        Func<Task<Result<T>>> current,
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
            return repeat(trip) is { } mismatch ? mismatch : await current();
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
            return await RunAsync(driverUserId, tripNumber, step, repeat, check, change, sideEffects, current,
                cancellationToken, retried: true);
        }

        if (outcome is not null)
        {
            return outcome;
        }

        await NotifyCoordinatorAsync(trip, step, cancellationToken);
        await PublishAsync(trip, step, cancellationToken);
        return await current();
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
        // shortcut: the sample trips have no order, so the order isn't moved (only with Drafts:Enabled); remove when the
        // dev seeder creates trips for real orders (trip ↔ order integration, KAN-294). DI-42.
        if (drafts.Value.Enabled && trip.OrderNumber.StartsWith(SampleOrderPrefix, StringComparison.Ordinal))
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
            DriverStep.Deliver => ($"Delivered · {trip.TripNumber}",
                $"Proof of delivery for {trip.OrderNumber} was sent from {trip.Destination.City}. Open the trip to see it."),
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
            DriverStep.Deliver => events.PublishAsync(
                new TripDelivered(trip.Id, trip.TripNumber, trip.OrderId, trip.OrderNumber, driver, trip.MechanicUserId,
                    trip.DeliveredAt!.Value), cancellationToken),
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

    public static TripError InvalidStep(Trip trip, DriverStep step) =>
        step == DriverStep.Complete && trip.Stage == TripStage.PickedUp
            ? new(TripErrorCodes.ProofOfDeliveryRequired, StatusCodes.Status409Conflict, "Proof of delivery needed",
                $"Send the proof of delivery for {trip.TripNumber} before completing it.", Stage(trip))
            : new(TripErrorCodes.InvalidStep, StatusCodes.Status409Conflict, "Not the next step",
                step switch
                {
                    DriverStep.Start => $"{trip.TripNumber} isn't ready to start.",
                    DriverStep.Pickup => $"Start {trip.TripNumber} before confirming the cargo pickup.",
                    DriverStep.Deliver => $"Confirm the cargo pickup of {trip.TripNumber} before the proof of delivery.",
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
