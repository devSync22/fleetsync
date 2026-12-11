using FleetSync.Modules.Auth.Contracts;
using FleetSync.Modules.Trips.Domain;
using FluentValidation;

namespace FleetSync.Modules.Trips.Application.DriverTrips;

// Driver reads (trips-driver-module-plan.md §3–4). Enums go out as kebab-case ("in-progress", "picked-up").

/// <summary>A trip as the driver app sees it: one shape for today, the lists and the details screen (plan §3).</summary>
/// <param name="PlannedEnd">End of the trip window; the app shows it when the order has no "deliver by".</param>
/// <param name="Notes">The driver's notes, oldest first. Empty until the notes step exists (KAN-310).</param>
/// <param name="IssueCount">Vehicle issues on this trip; 0 until Maintenance reports them (DI-41).</param>
internal sealed record DriverTripResponse(
    Guid Id,
    string TripNumber,
    Guid OrderId,
    string OrderNumber,
    string CustomerName,
    TripStatus Status,
    TripStage Stage,
    DateTimeOffset ScheduledStart,
    DateTimeOffset PlannedEnd,
    DateTimeOffset? DeliverBy,
    int? DistanceKm,
    DriverTripLocation Pickup,
    DriverTripLocation Destination,
    DriverTripVehicle? Vehicle,
    DriverTripCargo Cargo,
    string? CoordinatorNote,
    IReadOnlyList<DriverTripPerson> People,
    DateTimeOffset? StartedAt,
    int? StartOdometerKm,
    DateTimeOffset? CargoPickedUpAt,
    DateTimeOffset? DeliveredAt,
    DateTimeOffset? CompletedAt,
    int? EndOdometerKm,
    DateTimeOffset? CancelledAt,
    IReadOnlyList<TripNoteResponse> Notes,
    int IssueCount);

/// <param name="PlaceName">"Colombo Pharma warehouse"; null until Orders stores it (DI-36, DI-40).</param>
internal sealed record DriverTripLocation(
    string? PlaceName, string Address, string City, string? ContactName, string? ContactPhone);

/// <param name="LastOdometerKm">The vehicle's latest reading: Start trip can't go below it.</param>
internal sealed record DriverTripVehicle(Guid Id, string Plate, string Model, decimal CapacityTonnes, int LastOdometerKm);

internal sealed record DriverTripCargo(
    string CargoType, string Description, decimal WeightKg, int UnitsCount, string? UnitsDetail, string? Handling, string? Note);

/// <param name="UserId">Null for the customer until Orders shares the contact (DI-40).</param>
/// <param name="Name">Null when the person isn't known yet; the app shows "Not available yet".</param>
/// <param name="Detail">The company, for the customer.</param>
internal sealed record DriverTripPerson(Guid? UserId, string? Name, TripPersonRole Role, string? Detail, string? Phone);

internal enum TripPersonRole
{
    Coordinator,
    Mechanic,
    Customer,
}

internal sealed record TripNoteResponse(Guid Id, string Text, DateTimeOffset CreatedAt);

/// <summary>"This week" on Driver — Home: trips completed since Monday 00:00 Sri Lanka time.</summary>
/// <param name="DistanceKm">Driven distance: ending minus starting odometer (DI-07).</param>
internal sealed record WeeklyStatsResponse(int TripCount, int DistanceKm);

internal sealed record PagedResponse<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount);

/// <summary>
/// Driver — Profile. Name, contact, status and licence come from the Auth module; the rest is a draft until the
/// driver-profile contract exists (DI-39) and is null when not known.
/// </summary>
internal sealed record DriverProfileResponse(
    Guid UserId,
    string FullName,
    string? Email,
    string? Phone,
    bool IsActive,
    DriverLicenceClass LicenceClass,
    DateOnly? LicenceExpiry,
    string? LicenceNumber,
    string? Address,
    DateTimeOffset? MemberSince,
    DateTimeOffset? LastSignInAt);

/// <summary>?page=&amp;pageSize= on the driver lists: default 20, at most 100.</summary>
internal sealed record DriverTripPageQuery(int? Page, int? PageSize)
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    public int PageOrDefault => Page ?? 1;

    public int PageSizeOrDefault => PageSize ?? DefaultPageSize;
}

internal sealed class DriverTripPageQueryValidator : AbstractValidator<DriverTripPageQuery>
{
    public DriverTripPageQueryValidator()
    {
        RuleFor(q => q.Page).GreaterThanOrEqualTo(1);
        RuleFor(q => q.PageSize).InclusiveBetween(1, DriverTripPageQuery.MaxPageSize);
    }
}
