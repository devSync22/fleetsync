using FleetSync.Modules.Auth.Contracts;
using FleetSync.Modules.Fleet.Contracts;
using FleetSync.Modules.Trips.Domain;
using FluentValidation;

namespace FleetSync.Modules.Trips.Application.CoordinatorTrips;

// ── Requests ─────────────────────────────────────────────────────────────────────────────────────

/// <summary>
/// POST /api/trips. Leave out the times to use the order's window (pickup → deliver-by, or + 8 h). Give all three of
/// vehicle, driver and mechanic for an <c>assigned</c> trip, or none for a <c>draft</c> (DI-09).
/// </summary>
internal sealed record CreateTripRequest(
    string OrderNumber,
    DateTimeOffset? PlannedStart,
    DateTimeOffset? PlannedEnd,
    Guid? VehicleId,
    Guid? DriverUserId,
    Guid? MechanicUserId,
    string? Note);

/// <summary>GET /api/trips/candidates query. Leave out the times to use the order's window.</summary>
internal sealed record TripCandidatesQuery(string? OrderNumber, DateTimeOffset? PlannedStart, DateTimeOffset? PlannedEnd);

/// <summary>GET /api/trips/{tripNumber}/candidates query. Leave out the times to use the trip's current window.</summary>
internal sealed record TripWindowQuery(DateTimeOffset? PlannedStart, DateTimeOffset? PlannedEnd);

internal static class TripWindowRules
{
    /// <summary>Longest window a coordinator may plan; longer is almost certainly a typo in the date.</summary>
    public static readonly TimeSpan MaxLength = TimeSpan.FromDays(7);

    public const int NoteMaxLength = 500;
}

internal sealed class CreateTripRequestValidator : AbstractValidator<CreateTripRequest>
{
    public CreateTripRequestValidator()
    {
        RuleFor(r => r.OrderNumber).NotEmpty().MaximumLength(30);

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

        RuleFor(r => r.VehicleId)
            .Must((r, _) => AllOrNone(r))
            .WithMessage("Choose a vehicle, a driver and a mechanic together, or none of them to save a draft.");
        RuleFor(r => r.VehicleId).NotEqual(Guid.Empty);
        RuleFor(r => r.DriverUserId).NotEqual(Guid.Empty);
        RuleFor(r => r.MechanicUserId).NotEqual(Guid.Empty);

        RuleFor(r => r.Note).MaximumLength(TripWindowRules.NoteMaxLength);
    }

    private static bool AllOrNone(CreateTripRequest r)
    {
        var given = new[] { r.VehicleId, r.DriverUserId, r.MechanicUserId }.Count(id => id is not null);
        return given is 0 or 3;
    }
}

internal sealed class TripCandidatesQueryValidator : AbstractValidator<TripCandidatesQuery>
{
    public TripCandidatesQueryValidator()
    {
        RuleFor(q => q.OrderNumber).NotEmpty().MaximumLength(30);

        RuleFor(q => q.PlannedEnd)
            .NotNull().When(q => q.PlannedStart is not null).WithMessage("Give both the start and the end, or neither.");
        RuleFor(q => q.PlannedStart)
            .NotNull().When(q => q.PlannedEnd is not null).WithMessage("Give both the start and the end, or neither.");
        RuleFor(q => q.PlannedEnd)
            .Must((q, end) => end > q.PlannedStart).When(q => q.PlannedStart is not null && q.PlannedEnd is not null)
            .WithMessage("The trip must end after it starts.")
            .Must((q, end) => end - q.PlannedStart <= TripWindowRules.MaxLength)
            .When(q => q.PlannedStart is not null && q.PlannedEnd is not null)
            .WithMessage("A trip can't be planned for longer than 7 days.");
    }
}

internal sealed class TripWindowQueryValidator : AbstractValidator<TripWindowQuery>
{
    public TripWindowQueryValidator()
    {
        RuleFor(q => q.PlannedEnd)
            .NotNull().When(q => q.PlannedStart is not null).WithMessage("Give both the start and the end, or neither.");
        RuleFor(q => q.PlannedStart)
            .NotNull().When(q => q.PlannedEnd is not null).WithMessage("Give both the start and the end, or neither.");
        RuleFor(q => q.PlannedEnd)
            .Must((q, end) => end > q.PlannedStart).When(q => q.PlannedStart is not null && q.PlannedEnd is not null)
            .WithMessage("The trip must end after it starts.")
            .Must((q, end) => end - q.PlannedStart <= TripWindowRules.MaxLength)
            .When(q => q.PlannedStart is not null && q.PlannedEnd is not null)
            .WithMessage("A trip can't be planned for longer than 7 days.");
    }
}

// ── Responses ────────────────────────────────────────────────────────────────────────────────────

internal sealed record TripStopResponse(string Address, string City, string? ContactName, string? ContactPhone);

internal sealed record TripCargoResponse(string Type, string Description, decimal WeightKg, int UnitsCount);

/// <summary>An accepted, paid order without a trip ("Create trip → choose order"), with the window a trip would get.</summary>
internal sealed record ReadyOrderResponse(
    Guid OrderId,
    string OrderNumber,
    string CustomerName,
    TripStopResponse Pickup,
    TripStopResponse Destination,
    DateTimeOffset PickupAt,
    DateTimeOffset? DeliverBy,
    DateTimeOffset PlannedStart,
    DateTimeOffset PlannedEnd,
    TripCargoResponse Cargo,
    int? DistanceKm,
    VehicleType VehicleType,
    decimal QuotedTotal);

/// <summary>
/// Everything the Create trip page offers for one order and window. Every vehicle, active driver and active mechanic
/// is listed, available ones first; an unavailable one carries the reasons (e.g. <c>booked</c>,
/// <c>licence-expired</c>) and the trips it clashes with.
/// </summary>
internal sealed record TripCandidatesResponse(
    string OrderNumber,
    DateTimeOffset PlannedStart,
    DateTimeOffset PlannedEnd,
    VehicleType RequiredVehicleType,
    decimal CargoWeightKg,
    int TurnaroundMinutes,
    IReadOnlyList<VehicleCandidate> Vehicles,
    IReadOnlyList<DriverCandidate> Drivers,
    IReadOnlyList<MechanicCandidate> Mechanics);

internal sealed record VehicleCandidate(
    Guid VehicleId,
    string Plate,
    string Description,
    VehicleType VehicleType,
    decimal CapacityTonnes,
    string HomeBase,
    VehicleStatus Status,
    int CurrentOdometerKm,
    bool Available,
    IReadOnlyList<string> Reasons,
    IReadOnlyList<string> ConflictingTrips);

/// <summary>A driver. The licence is checked against the order's quoted vehicle type; create re-checks the chosen vehicle.</summary>
internal sealed record DriverCandidate(
    Guid UserId,
    string Name,
    string? Phone,
    DriverLicenceClass LicenceClass,
    DateOnly? LicenceExpiry,
    DateTimeOffset? LastTripEndedAt,
    int TripsThisWeek,
    bool Available,
    IReadOnlyList<string> Reasons,
    IReadOnlyList<string> ConflictingTrips);

/// <summary>A mechanic. <see cref="OverlappingTrips"/> of <see cref="MaxTrips"/> are already taken in this window (DI-09).</summary>
internal sealed record MechanicCandidate(
    Guid UserId,
    string Name,
    string? Phone,
    int OverlappingTrips,
    int MaxTrips,
    bool Available,
    IReadOnlyList<string> Reasons,
    IReadOnlyList<string> ConflictingTrips);

internal sealed record AssignedVehicleResponse(Guid VehicleId, string Plate, string Description);

internal sealed record AssignedPersonResponse(Guid UserId, string Name, string? Phone);

/// <summary>Who was told about the new trip; the web's "Notifications sent" list.</summary>
internal sealed record NotifiedResponse(Guid UserId, string Name, string Role);

/// <summary>The trip just created (201).</summary>
internal sealed record CreatedTripResponse(
    Guid TripId,
    string TripNumber,
    TripStatus Status,
    Guid OrderId,
    string OrderNumber,
    string CustomerName,
    string Route,
    DateTimeOffset PlannedStart,
    DateTimeOffset PlannedEnd,
    TripCargoResponse Cargo,
    AssignedVehicleResponse? Vehicle,
    AssignedPersonResponse? Driver,
    AssignedPersonResponse? Mechanic,
    string? Note,
    DateTimeOffset CreatedAt,
    IReadOnlyList<NotifiedResponse> Notified);
