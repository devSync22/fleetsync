using FleetSync.Modules.Auth.Contracts;
using FleetSync.Modules.Fleet.Contracts;
using FleetSync.Modules.Trips.Domain;
using FluentValidation;

namespace FleetSync.Modules.Trips.Application.Availability;

/// <summary>GET /api/availability/day?date=2026-11-03: the Availability page for one Sri Lankan calendar day.</summary>
internal sealed record AvailabilityDayQuery(DateOnly? Date)
{
    /// <summary>How far from today the page can look, so a typo can't ask for the year 9999.</summary>
    public const int MaxDaysFromToday = 366;
}

internal sealed class AvailabilityDayQueryValidator : AbstractValidator<AvailabilityDayQuery>
{
    public AvailabilityDayQueryValidator(TimeProvider clock)
    {
        RuleFor(q => q.Date).NotNull().WithMessage("Choose a day (yyyy-MM-dd).");

        // A separate rule: When() covers every rule before it in a chain, so it would also switch off NotNull.
        RuleFor(q => q.Date)
            .Must(date => Math.Abs(date!.Value.DayNumber - Common.LocalTime.DayOf(clock.GetUtcNow()).DayNumber)
                          <= AvailabilityDayQuery.MaxDaysFromToday)
            .When(q => q.Date is not null)
            .WithMessage("Choose a day within a year of today.");
    }
}

/// <summary>
/// One day's schedule. <see cref="DayStart"/> and <see cref="DayEnd"/> are the day's midnights in Sri Lanka, as UTC.
/// Each booking also carries its times as Sri Lankan "HH:mm", clipped to the day ("00:00" when it started the day
/// before, "24:00" when it runs past midnight), which is what the timeline draws.
/// </summary>
internal sealed record AvailabilityDayResponse(
    DateOnly Date,
    DateTimeOffset DayStart,
    DateTimeOffset DayEnd,
    int TurnaroundMinutes,
    int MaxTripsPerMechanic,
    IReadOnlyList<VehicleDayResponse> Vehicles,
    IReadOnlyList<DriverDayResponse> Drivers,
    IReadOnlyList<MechanicDayResponse> Mechanics);

/// <summary>A vehicle that isn't retired, with its trips and workshop time on the day.</summary>
internal sealed record VehicleDayResponse(
    Guid VehicleId,
    string Plate,
    string Model,
    VehicleType VehicleType,
    decimal CapacityTonnes,
    string HomeBase,
    VehicleStatus Status,
    IReadOnlyList<DayBookingResponse> Bookings);

/// <summary>An active driver. <see cref="LicenceValid"/> is for the chosen day (a missing expiry counts as not valid).</summary>
internal sealed record DriverDayResponse(
    Guid UserId,
    string FullName,
    string Initials,
    DriverLicenceClass LicenceClass,
    DateOnly? LicenceExpiry,
    bool LicenceValid,
    IReadOnlyList<DayBookingResponse> Bookings);

/// <summary>
/// An active mechanic. A mechanic can support up to <see cref="AvailabilityDayResponse.MaxTripsPerMechanic"/>
/// overlapping trips (DI-09), so a booking doesn't make them unavailable; <see cref="PeakOverlappingTrips"/> is the
/// most trips they support at once on the day.
/// </summary>
internal sealed record MechanicDayResponse(
    Guid UserId,
    string FullName,
    string Initials,
    int PeakOverlappingTrips,
    IReadOnlyList<DayBookingResponse> Bookings);

/// <summary>
/// A block on the timeline. <c>kind</c> is <c>trip</c> (label = trip number) or <c>service</c> (the vehicle is under
/// maintenance or out of service: the whole day, today and later). <see cref="Start"/>/<see cref="End"/> are the
/// real instants; an in-progress trip that runs late ends now, a completed one ends when it was completed.
/// </summary>
internal sealed record DayBookingResponse(
    string Kind,
    string Label,
    string? TripNumber,
    TripStatus? TripStatus,
    DateTimeOffset Start,
    DateTimeOffset End,
    string StartTime,
    string EndTime);
