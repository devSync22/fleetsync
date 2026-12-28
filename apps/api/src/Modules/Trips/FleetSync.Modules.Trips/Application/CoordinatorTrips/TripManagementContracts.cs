using FleetSync.Modules.Auth.Contracts;
using FleetSync.Modules.Fleet.Contracts;
using FleetSync.Modules.Trips.Domain;
using FluentValidation;

namespace FleetSync.Modules.Trips.Application.CoordinatorTrips;

// ── Requests ─────────────────────────────────────────────────────────────────────────────────────

/// <summary>
/// GET /api/trips. <see cref="Status"/>: draft, assigned, in-progress, completed or cancelled. <see cref="Search"/>
/// matches the trip number, order number or customer. <see cref="Date"/> is a Sri Lankan day of the planned start.
/// </summary>
internal sealed record TripListQuery(string? Status, string? Search, DateOnly? Date, int? Page, int? PageSize)
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    public static readonly IReadOnlyDictionary<string, TripStatus> Statuses = new Dictionary<string, TripStatus>
    {
        ["draft"] = TripStatus.Draft,
        ["assigned"] = TripStatus.Assigned,
        ["in-progress"] = TripStatus.InProgress,
        ["completed"] = TripStatus.Completed,
        ["cancelled"] = TripStatus.Cancelled,
    };
}

/// <summary>
/// PUT /api/trips/{tripNumber}/assignment: assign a draft, or reassign before the driver starts (reason required).
/// Leave out the times to keep the trip's current window.
/// </summary>
internal sealed record AssignTripRequest(
    Guid VehicleId,
    Guid DriverUserId,
    Guid MechanicUserId,
    DateTimeOffset? PlannedStart,
    DateTimeOffset? PlannedEnd,
    string? Reason);

/// <summary>POST /api/trips/{tripNumber}/cancel (use case Provide Cancellation Reason).</summary>
internal sealed record CancelTripRequest(string Reason);

/// <summary>The coordinator closes the trip for the driver (KAN-294): the ending odometer and why the driver couldn't.</summary>
internal sealed record MarkTripCompletedRequest(int? EndOdometerKm, string Reason);

internal sealed class TripListQueryValidator : AbstractValidator<TripListQuery>
{
    public TripListQueryValidator()
    {
        RuleFor(q => q.Status)
            .Must(s => s is null || TripListQuery.Statuses.ContainsKey(s))
            .WithMessage("Use draft, assigned, in-progress, completed or cancelled.");
        RuleFor(q => q.Search).MaximumLength(100);
        RuleFor(q => q.Page).GreaterThanOrEqualTo(1);
        RuleFor(q => q.PageSize).InclusiveBetween(1, TripListQuery.MaxPageSize);
    }
}

internal sealed class AssignTripRequestValidator : AbstractValidator<AssignTripRequest>
{
    public AssignTripRequestValidator()
    {
        RuleFor(r => r.VehicleId).NotEmpty();
        RuleFor(r => r.DriverUserId).NotEmpty();
        RuleFor(r => r.MechanicUserId).NotEmpty();

        RuleFor(r => r.PlannedEnd)
            .NotNull().When(r => r.PlannedStart is not null).WithMessage("Give both the start and the end, or neither.");
        RuleFor(r => r.PlannedStart)
            .NotNull().When(r => r.PlannedEnd is not null).WithMessage("Give both the start and the end, or neither.");
        RuleFor(r => r.PlannedEnd)
            .Must((r, end) => end > r.PlannedStart).When(r => r.PlannedStart is not null && r.PlannedEnd is not null)
            .WithMessage("The trip must end after it starts.")
            .Must((r, end) => end - r.PlannedStart <= TripWindowRules.MaxLength)
            .When(r => r.PlannedStart is not null && r.PlannedEnd is not null)
            .WithMessage("A trip can't be planned for longer than 7 days.");

        RuleFor(r => r.Reason).MaximumLength(TripWindowRules.NoteMaxLength);
    }
}

internal sealed class CancelTripRequestValidator : AbstractValidator<CancelTripRequest>
{
    public CancelTripRequestValidator()
    {
        RuleFor(r => r.Reason).NotEmpty().WithMessage("Give a reason for the cancellation.")
            .MaximumLength(TripWindowRules.NoteMaxLength);
    }
}

internal sealed class MarkTripCompletedRequestValidator : AbstractValidator<MarkTripCompletedRequest>
{
    public MarkTripCompletedRequestValidator()
    {
        RuleFor(r => r.EndOdometerKm).NotNull().WithMessage("Enter the ending odometer reading.")
            .GreaterThan(0).WithMessage("The odometer reading must be more than 0 km.");
        RuleFor(r => r.Reason).NotEmpty().WithMessage("Say why the driver couldn't complete the trip.")
            .MaximumLength(TripWindowRules.NoteMaxLength);
    }
}

// ── Shared pieces ────────────────────────────────────────────────────────────────────────────────

internal sealed record TripPersonRef(Guid UserId, string Name);

internal sealed record TripVehicleRef(Guid VehicleId, string Plate);

// ── List ─────────────────────────────────────────────────────────────────────────────────────────

/// <summary>
/// One row of the Trips table. Flags: <see cref="NotStartedOnTime"/> (assigned, planned start passed),
/// <see cref="EndOdometerMissing"/> (delivered but not completed), <see cref="CompletedToday"/> (Sri Lankan day).
/// </summary>
internal sealed record TripListItemResponse(
    Guid TripId,
    string TripNumber,
    string OrderNumber,
    string CustomerName,
    string Route,
    TripStatus Status,
    TripStage Stage,
    DateTimeOffset PlannedStart,
    DateTimeOffset PlannedEnd,
    TripVehicleRef? Vehicle,
    TripPersonRef? Driver,
    TripPersonRef? Mechanic,
    DateTimeOffset? StartedAt,
    int? StartOdometerKm,
    DateTimeOffset? CargoPickedUpAt,
    DateTimeOffset? CompletedAt,
    bool NotStartedOnTime,
    bool EndOdometerMissing,
    bool CompletedToday);

/// <summary>Trips per status for the tabs, with the search and date applied but not the status filter.</summary>
internal sealed record TripCounts(int All, int Draft, int Assigned, int InProgress, int Completed, int Cancelled);

internal sealed record TripListResponse(
    IReadOnlyList<TripListItemResponse> Items, int Page, int PageSize, int TotalCount, TripCounts Counts);

// ── Attention ────────────────────────────────────────────────────────────────────────────────────

/// <summary>Kind: <c>not-started</c> or <c>odometer-missing</c>.</summary>
internal sealed record AttentionItemResponse(string Kind, string TripNumber, string Title, string Description, DateTimeOffset Since);

/// <summary>Action: <c>started</c> or <c>completed</c>.</summary>
internal sealed record DriverUpdateResponse(DateTimeOffset Time, string DriverName, string Action, string TripNumber, string Detail);

/// <summary>
/// <see cref="CompletedToday"/>: trips completed so far on the Sri Lankan day, for the Trips page's KPI (the list is
/// paged and filtered, so the page can't count it).
/// </summary>
internal sealed record TripAttentionResponse(
    IReadOnlyList<AttentionItemResponse> Attention, IReadOnlyList<DriverUpdateResponse> DriverUpdates, int CompletedToday);

// ── Details ──────────────────────────────────────────────────────────────────────────────────────

/// <summary>The order side of a trip. Status values are the Orders API ones; null when Orders can't be read.</summary>
internal sealed record TripOrderResponse(
    Guid OrderId,
    string OrderNumber,
    string CustomerName,
    string? ContactName,
    string? ContactPhone,
    string? ContactEmail,
    string? OrderStatus,
    string? PaymentStatus,
    decimal? QuotedTotal);

internal sealed record TripCargoDetailResponse(
    string Type, string Description, decimal WeightKg, int UnitsCount, string? UnitsDetail, string? Handling, string? Note);

internal sealed record TripVehicleResponse(Guid VehicleId, string Plate, string Description, VehicleType VehicleType);

internal sealed record TripDriverResponse(Guid UserId, string Name, string? Phone, DriverLicenceClass? LicenceClass);

internal sealed record TripMechanicResponse(Guid UserId, string Name, string? Phone);

internal sealed record TripNoteResponse(string Text, string AddedBy);

/// <summary>What the driver has recorded so far (driver plan).</summary>
internal sealed record TripProgressResponse(
    DateTimeOffset? StartedAt,
    int? StartOdometerKm,
    DateTimeOffset? CargoPickedUpAt,
    string? PickupHandedOverBy,
    PickupCargoCondition? PickupCargoCondition,
    string? PickupSealNumber,
    DateTimeOffset? DeliveredAt,
    DateTimeOffset? CompletedAt,
    int? EndOdometerKm);

internal sealed record TripCancellationInfo(DateTimeOffset CancelledAt, TripPersonRef CancelledBy, string Reason);

/// <summary>Set only when the coordinator closed the trip for the driver (KAN-294).</summary>
internal sealed record TripMarkedCompletedInfo(DateTimeOffset CompletedAt, TripPersonRef MarkedBy, string Reason);

/// <summary>One assignment in the history (DI-08). <see cref="EndedAt"/> is null for the current one.</summary>
internal sealed record TripAssignmentResponse(
    TripVehicleRef Vehicle,
    TripPersonRef Driver,
    TripPersonRef Mechanic,
    TripPersonRef AssignedBy,
    DateTimeOffset AssignedAt,
    DateTimeOffset? EndedAt,
    string? Reason);

/// <summary>One line of the Activity list (newest first).</summary>
internal sealed record TripActivityResponse(TripEventType Type, DateTimeOffset OccurredAt, string? ActorName, string? Detail);

internal sealed record TripDetailResponse(
    Guid TripId,
    string TripNumber,
    TripStatus Status,
    TripStage Stage,
    TripOrderResponse Order,
    string Route,
    TripStopResponse Pickup,
    TripStopResponse Destination,
    DateTimeOffset? DeliverBy,
    TripCargoDetailResponse Cargo,
    int? DistanceKm,
    VehicleType RequiredVehicleType,
    DateTimeOffset PlannedStart,
    DateTimeOffset PlannedEnd,
    TripVehicleResponse? Vehicle,
    TripDriverResponse? Driver,
    TripMechanicResponse? Mechanic,
    TripNoteResponse? Note,
    TripPersonRef CreatedBy,
    DateTimeOffset CreatedAt,
    TripProgressResponse Progress,
    TripCancellationInfo? Cancellation,
    TripMarkedCompletedInfo? MarkedCompleted,
    bool CanBeChanged,
    bool CanBeCancelled,
    bool CanBeMarkedCompleted,
    IReadOnlyList<TripAssignmentResponse> Assignments,
    IReadOnlyList<TripActivityResponse> Activity);

// ── Cancel ───────────────────────────────────────────────────────────────────────────────────────

/// <summary>
/// What the Trip cancelled page shows. <see cref="AwaitsRefund"/>: the order was paid, so the refund process
/// (after PayHere) will refund <see cref="RefundAmount"/> in full; nothing has been refunded yet.
/// </summary>
internal sealed record TripCancellationResponse(
    Guid TripId,
    string TripNumber,
    string OrderNumber,
    string CustomerName,
    TripStatus StatusWhenCancelled,
    TripStage StageWhenCancelled,
    DateTimeOffset CancelledAt,
    TripPersonRef CancelledBy,
    string Reason,
    string? VehiclePlate,
    string? DriverName,
    string? MechanicName,
    int? StartOdometerKm,
    bool AwaitsRefund,
    decimal? RefundAmount,
    IReadOnlyList<NotifiedResponse> Notified);
