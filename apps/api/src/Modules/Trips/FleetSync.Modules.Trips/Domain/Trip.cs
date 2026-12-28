using System.Globalization;
using FleetSync.Modules.Fleet.Contracts;

namespace FleetSync.Modules.Trips.Domain;

/// <summary>
/// A trip that carries one order (EER TRIP + DI-07, DI-35; trips-availability-plan.md §4). Every change goes through a
/// method here, which also writes the matching <see cref="TripEvent"/>. The coordinator creates, assigns, reschedules
/// and cancels; the driver starts, picks up, delivers and completes (driver plan §2).
/// </summary>
internal sealed class Trip
{
    /// <summary>When an order has no "deliver by", the trip window is the pickup time plus this (§5).</summary>
    public static readonly TimeSpan DefaultDuration = TimeSpan.FromHours(8);

    private readonly List<TripAssignment> _assignments = [];
    private readonly List<TripEvent> _events = [];

    private Trip()
    {
    }

    public Guid Id { get; private set; }

    /// <summary>"TRP-2300": what people and URLs use. The GUID stays the key.</summary>
    public string TripNumber { get; private set; } = string.Empty;

    // ── The order, copied when the trip is created ──────────────────────────────────────────────

    public Guid OrderId { get; private set; }

    public string OrderNumber { get; private set; } = string.Empty;

    public string CustomerName { get; private set; } = string.Empty;

    public TripStop Pickup { get; private set; } = null!;

    public TripStop Destination { get; private set; } = null!;

    public DateTimeOffset? DeliverBy { get; private set; }

    public TripCargo Cargo { get; private set; } = null!;

    public int? DistanceKm { get; private set; }

    /// <summary>The vehicle type the order was quoted for: the smallest that may carry it.</summary>
    public VehicleType RequiredVehicleType { get; private set; }

    // ── Plan and assignment ─────────────────────────────────────────────────────────────────────

    public TripStatus Status { get; private set; }

    /// <summary>The window used for availability (DI-07): the order's pickup time unless the coordinator changed it.</summary>
    public DateTimeOffset PlannedStart { get; private set; }

    /// <summary>The order's "deliver by", or <see cref="PlannedStart"/> + 8 h, unless the coordinator changed it.</summary>
    public DateTimeOffset PlannedEnd { get; private set; }

    /// <summary>The current assignment; empty while <see cref="TripStatus.Draft"/> (EER 0..1). History: <see cref="Assignments"/>.</summary>
    public Guid? VehicleId { get; private set; }

    public Guid? DriverUserId { get; private set; }

    public Guid? MechanicUserId { get; private set; }

    public Guid CreatedByUserId { get; private set; }

    /// <summary>The coordinator's note for the driver.</summary>
    public string? CoordinatorNote { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    // ── Driver progress (written only by the driver's steps) ───────────────────────────────────

    public DateTimeOffset? StartedAt { get; private set; }

    public int? StartOdometerKm { get; private set; }

    /// <summary>Set by the pickup step; from then on the trip can't be cancelled (DI-06).</summary>
    public DateTimeOffset? CargoPickedUpAt { get; private set; }

    /// <summary>Who handed the cargo over at pickup (DI-35).</summary>
    public string? PickupHandedOverBy { get; private set; }

    public PickupCargoCondition? PickupCargoCondition { get; private set; }

    public string? PickupSealNumber { get; private set; }

    /// <summary>Set when the proof of delivery is submitted.</summary>
    public DateTimeOffset? DeliveredAt { get; private set; }

    public DateTimeOffset? CompletedAt { get; private set; }

    public int? EndOdometerKm { get; private set; }

    /// <summary>Who closed the trip: the driver, or the coordinator for them (<see cref="MarkCompleted"/>).</summary>
    public Guid? CompletedByUserId { get; private set; }

    /// <summary>Why the coordinator closed the trip for the driver; null when the driver completed it.</summary>
    public string? CompletionReason { get; private set; }

    // ── Cancellation ───────────────────────────────────────────────────────────────────────────

    public DateTimeOffset? CancelledAt { get; private set; }

    public Guid? CancelledByUserId { get; private set; }

    public string? CancellationReason { get; private set; }

    /// <summary>PostgreSQL xmin: a coordinator cancelling while the driver picks up — exactly one wins (driver plan §5).</summary>
    public uint Version { get; private set; }

    /// <summary>The assignments loaded with the trip (all of them when the query includes them).</summary>
    public IReadOnlyList<TripAssignment> Assignments => _assignments;

    public IReadOnlyList<TripEvent> Events => _events;

    /// <summary>Worked out from the driver's timestamps, never stored (driver plan §2).</summary>
    public TripStage Stage =>
        DeliveredAt is not null ? TripStage.Delivered
        : CargoPickedUpAt is not null ? TripStage.PickedUp
        : StartedAt is not null ? TripStage.Started
        : TripStage.NotStarted;

    /// <summary>
    /// The driver's state machine (driver plan §2): assigned → start → pickup → proof of delivery → complete. A step
    /// is allowed only from the state before it; cancelled and completed trips allow none.
    /// </summary>
    public bool Allows(DriverStep step) => step switch
    {
        DriverStep.Start => Status == TripStatus.Assigned,
        DriverStep.Pickup => Status == TripStatus.InProgress && Stage == TripStage.Started,
        DriverStep.Deliver => Status == TripStatus.InProgress && Stage == TripStage.PickedUp,
        // Only after the proof of delivery (KAN-318, DI-42 resolved).
        DriverStep.Complete => Status == TripStatus.InProgress && Stage == TripStage.Delivered,
        _ => false,
    };

    /// <summary>The step already happened (its timestamp is set): a repeat of it changes nothing.</summary>
    public bool HasDone(DriverStep step) => step switch
    {
        DriverStep.Start => StartedAt is not null,
        DriverStep.Pickup => CargoPickedUpAt is not null,
        DriverStep.Deliver => DeliveredAt is not null,
        DriverStep.Complete => CompletedAt is not null,
        _ => false,
    };

    /// <summary>Assigned or in progress: the trip holds its vehicle, driver and mechanic (§5).</summary>
    public bool IsActive => Status is TripStatus.Assigned or TripStatus.InProgress;

    /// <summary>The coordinator may change the assignment or the times only before the driver starts.</summary>
    public bool CanBeChanged => Status is TripStatus.Draft or TripStatus.Assigned;

    /// <summary>Draft, assigned, or in progress before the cargo is picked up (DI-06).</summary>
    public bool CanBeCancelled =>
        (Status is TripStatus.Draft or TripStatus.Assigned or TripStatus.InProgress) && CargoPickedUpAt is null;

    /// <summary>
    /// The coordinator may close the trip for the driver (KAN-294) at the same point the driver could: in progress, after
    /// the proof of delivery.
    /// </summary>
    public bool CanBeMarkedCompleted => Allows(DriverStep.Complete);

    /// <summary>The trip window when the coordinator doesn't choose one (§5, DI-07).</summary>
    public static (DateTimeOffset Start, DateTimeOffset End) DefaultWindow(DateTimeOffset pickupAt, DateTimeOffset? deliverBy) =>
        (pickupAt, deliverBy is { } end && end > pickupAt ? end : pickupAt + DefaultDuration);

    /// <summary>The coordinator creates a trip for a paid order. It starts as a draft; <see cref="Assign"/> completes it.</summary>
    public static Trip Create(
        string tripNumber,
        TripOrder order,
        DateTimeOffset plannedStart,
        DateTimeOffset plannedEnd,
        Guid createdByUserId,
        string? coordinatorNote,
        DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tripNumber);
        ArgumentException.ThrowIfNullOrWhiteSpace(order.OrderNumber);
        RequireWindow(plannedStart, plannedEnd);

        // Each trip keeps its own copies: EF Core stores these values inside the trip's row, and one instance can't
        // belong to two trips (same rule as the Orders module).
        var trip = new Trip
        {
            Id = Guid.CreateVersion7(now),
            TripNumber = tripNumber,
            OrderId = order.OrderId,
            OrderNumber = order.OrderNumber,
            CustomerName = order.CustomerName,
            Pickup = order.Pickup with { },
            Destination = order.Destination with { },
            DeliverBy = order.DeliverBy,
            Cargo = order.Cargo with { },
            DistanceKm = order.DistanceKm,
            RequiredVehicleType = order.VehicleType,
            Status = TripStatus.Draft,
            PlannedStart = plannedStart,
            PlannedEnd = plannedEnd,
            CreatedByUserId = createdByUserId,
            CoordinatorNote = Clean(coordinatorNote),
            CreatedAt = now,
            UpdatedAt = now,
        };
        trip.Record(TripEventType.Created, now, createdByUserId);
        return trip;
    }

    /// <summary>
    /// Assigns a vehicle, a driver and a mechanic — all three, a trip never leaves draft without a mechanic (DI-09).
    /// The first assignment moves a draft to <see cref="TripStatus.Assigned"/>. Reassigning an assigned trip needs a
    /// reason and closes the previous <see cref="TripAssignment"/>, so the assignments must be loaded.
    /// Availability (overlaps, licence, capacity) is checked by the application before calling this.
    /// </summary>
    public TripAssignment Assign(
        Guid vehicleId, Guid driverUserId, Guid mechanicUserId, Guid coordinatorUserId, string? reason, DateTimeOffset now)
    {
        RequireCoordinator(CanBeChanged, "assigned");
        if (vehicleId == Guid.Empty || driverUserId == Guid.Empty || mechanicUserId == Guid.Empty)
        {
            throw new ArgumentException("A trip needs a vehicle, a driver and a mechanic.");
        }

        var reassigning = Status == TripStatus.Assigned;
        if (reassigning)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(reason);
            var current = _assignments.SingleOrDefault(a => a.IsCurrent)
                ?? throw new InvalidOperationException($"Load {TripNumber}'s assignments before reassigning it.");
            current.End(now);
        }

        var assignment = new TripAssignment(
            Id, vehicleId, driverUserId, mechanicUserId, coordinatorUserId, reassigning ? Clean(reason) : null, now);
        _assignments.Add(assignment);

        VehicleId = vehicleId;
        DriverUserId = driverUserId;
        MechanicUserId = mechanicUserId;
        Status = TripStatus.Assigned;
        Record(reassigning ? TripEventType.Reassigned : TripEventType.Assigned, now, coordinatorUserId, assignment.Reason);
        return assignment;
    }

    /// <summary>The coordinator changes the trip window before the driver starts (DI-07).</summary>
    public void Reschedule(DateTimeOffset plannedStart, DateTimeOffset plannedEnd, Guid coordinatorUserId, DateTimeOffset now)
    {
        RequireCoordinator(CanBeChanged, "rescheduled");
        RequireWindow(plannedStart, plannedEnd);

        PlannedStart = plannedStart;
        PlannedEnd = plannedEnd;
        Record(TripEventType.Rescheduled, now, coordinatorUserId,
            $"{plannedStart.ToString("O", CultureInfo.InvariantCulture)} – {plannedEnd.ToString("O", CultureInfo.InvariantCulture)}");
    }

    /// <summary>
    /// The driver starts the trip with the vehicle's odometer. The Fleet module checks the reading isn't below the
    /// vehicle's last one; "scheduled today" is checked by the application.
    /// </summary>
    public void Start(Guid driverUserId, int startOdometerKm, DateTimeOffset now)
    {
        RequireDriverStep(driverUserId, Allows(DriverStep.Start), "start");
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(startOdometerKm);

        StartedAt = now;
        StartOdometerKm = startOdometerKm;
        Status = TripStatus.InProgress;
        Record(TripEventType.Started, now, driverUserId, $"{startOdometerKm} km");
    }

    /// <summary>The driver loaded the cargo. From now on the trip can't be cancelled (DI-06).</summary>
    public void RecordPickup(
        Guid driverUserId, string handedOverBy, PickupCargoCondition condition, string? sealNumber, DateTimeOffset now)
    {
        RequireDriverStep(driverUserId, Allows(DriverStep.Pickup), "pick up the cargo");
        ArgumentException.ThrowIfNullOrWhiteSpace(handedOverBy);

        CargoPickedUpAt = now;
        PickupHandedOverBy = handedOverBy.Trim();
        PickupCargoCondition = condition;
        PickupSealNumber = Clean(sealNumber);
        Record(TripEventType.PickedUp, now, driverUserId);
    }

    /// <summary>The driver submitted the proof of delivery; called by <see cref="ProofOfDelivery.Submit"/>.</summary>
    public void RecordDelivery(Guid driverUserId, DateTimeOffset now)
    {
        RequireDriverStep(driverUserId, Allows(DriverStep.Deliver), "record the delivery");

        DeliveredAt = now;
        Record(TripEventType.Delivered, now, driverUserId);
    }

    /// <summary>The driver closes the trip with the ending odometer, which must be above the start.</summary>
    public void Complete(Guid driverUserId, int endOdometerKm, DateTimeOffset now)
    {
        RequireDriverStep(driverUserId, Allows(DriverStep.Complete), "complete");
        Close(driverUserId, endOdometerKm, null, now);
    }

    /// <summary>
    /// The coordinator closes the trip for the driver (e.g. the driver's phone died after the delivery), with the ending
    /// odometer and a reason. Same point as the driver's step: in progress, after the proof of delivery.
    /// </summary>
    public void MarkCompleted(Guid coordinatorUserId, int endOdometerKm, string reason, DateTimeOffset now)
    {
        if (Status == TripStatus.InProgress && Stage != TripStage.Delivered)
        {
            throw new TripRuleException(TripErrorCodes.ProofOfDeliveryRequired, TripNumber, Status,
                $"The driver hasn't sent the proof of delivery for {TripNumber} yet, so it can't be marked completed.");
        }

        RequireCoordinator(CanBeMarkedCompleted, "marked completed");
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        Close(coordinatorUserId, endOdometerKm, reason.Trim(), now);
    }

    private void Close(Guid userId, int endOdometerKm, string? reason, DateTimeOffset now)
    {
        if (endOdometerKm <= StartOdometerKm)
        {
            throw new TripRuleException(TripErrorCodes.OdometerNotAboveStart, TripNumber, Status,
                $"{TripNumber} started at {StartOdometerKm} km; the ending reading must be higher.");
        }

        CompletedAt = now;
        EndOdometerKm = endOdometerKm;
        CompletedByUserId = userId;
        CompletionReason = reason;
        Status = TripStatus.Completed;
        // The detail stays "<km> km" (the web reads the number from it); the reason has its own column.
        Record(TripEventType.Completed, now, userId, $"{endOdometerKm} km");
    }

    /// <summary>The coordinator cancels the trip, with a reason (use case Provide Cancellation Reason).</summary>
    public void Cancel(Guid coordinatorUserId, string reason, DateTimeOffset now)
    {
        if (CargoPickedUpAt is not null && Status == TripStatus.InProgress)
        {
            throw new TripRuleException(TripErrorCodes.CargoPickedUp, TripNumber, Status,
                $"The cargo of {TripNumber} was already picked up, so the trip can't be cancelled.");
        }

        RequireCoordinator(CanBeCancelled, "cancelled");
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        CancelledAt = now;
        CancelledByUserId = coordinatorUserId;
        CancellationReason = reason.Trim();
        Status = TripStatus.Cancelled;
        Record(TripEventType.Cancelled, now, coordinatorUserId, CancellationReason);
    }

    private static void RequireWindow(DateTimeOffset plannedStart, DateTimeOffset plannedEnd)
    {
        if (plannedEnd <= plannedStart)
        {
            throw new ArgumentException("The trip must end after it starts.", nameof(plannedEnd));
        }
    }

    private void RequireCoordinator(bool allowed, string action)
    {
        if (!allowed)
        {
            throw new TripRuleException(TripErrorCodes.InvalidTransition, TripNumber, Status,
                $"{TripNumber} is {Status}, so it can't be {action}.");
        }
    }

    private void RequireDriverStep(Guid driverUserId, bool allowed, string step)
    {
        if (Status == TripStatus.Cancelled)
        {
            throw new TripRuleException(TripErrorCodes.Cancelled, TripNumber, Status, $"{TripNumber} was cancelled.");
        }

        if (driverUserId != DriverUserId)
        {
            throw new InvalidOperationException($"{TripNumber} isn't assigned to this driver.");
        }

        if (!allowed)
        {
            throw new TripRuleException(TripErrorCodes.InvalidStep, TripNumber, Status,
                $"{TripNumber} is {Status} ({Stage}), so the driver can't {step} now.");
        }
    }

    private void Record(TripEventType type, DateTimeOffset now, Guid? actorUserId, string? detail = null)
    {
        _events.Add(TripEvent.Create(Id, type, now, actorUserId, detail));
        UpdatedAt = now;
    }

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
