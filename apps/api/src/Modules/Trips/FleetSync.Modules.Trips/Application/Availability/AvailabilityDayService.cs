using FleetSync.Modules.Auth.Contracts;
using FleetSync.Modules.Fleet.Contracts;
using FleetSync.Modules.Trips.Application.Common;
using FleetSync.Modules.Trips.Domain;
using FleetSync.Modules.Trips.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FleetSync.Modules.Trips.Application.Availability;

/// <summary>
/// The Availability page (trips-availability-plan.md §7, KAN-301/302): every vehicle, active driver and active mechanic
/// with what holds them on one Sri Lankan day. Built from trip assignments; driver leave (DI-17) and Maintenance's
/// service bookings (DI-15) are not recorded yet, so a vehicle under maintenance or out of service is shown as in the
/// workshop all day.
/// </summary>
internal sealed class AvailabilityDayService(
    TripsDbContext db,
    TripBookings bookings,
    IVehicleDirectory vehicles,
    IStaffDirectory staff,
    TimeProvider clock)
{
    internal const string TripKind = "trip";
    internal const string ServiceKind = "service";

    /// <summary>Trips that held their vehicle and people: drafts hold nothing and cancelled trips released them.</summary>
    private static readonly TripStatus[] HoldingStatuses = [TripStatus.Assigned, TripStatus.InProgress, TripStatus.Completed];

    public async Task<AvailabilityDayResponse> GetDayAsync(DateOnly date, CancellationToken cancellationToken)
    {
        var dayStart = LocalTime.At(date, TimeOnly.MinValue);
        var dayEnd = LocalTime.At(date.AddDays(1), TimeOnly.MinValue);
        var now = clock.GetUtcNow();

        var trips = await LoadTripsAsync(dayStart, dayEnd, now, cancellationToken);
        var vehicleList = await vehicles.ListVehiclesAsync(cancellationToken);
        var drivers = await staff.ListActiveDriversAsync(cancellationToken);
        var mechanics = await staff.ListActiveMechanicsAsync(cancellationToken);

        // Status is today's, not history: only today and later days show the workshop block.
        var showWorkshop = date >= LocalTime.DayOf(now);

        var vehicleDays = vehicleList
            .Select(v =>
            {
                var blocks = trips.Where(t => t.VehicleId == v.Id).Select(t => t.Booking).ToList();
                if (showWorkshop && WorkshopLabel(v.Status) is { } label)
                {
                    blocks.Insert(0, Block(ServiceKind, label, null, null, dayStart, dayEnd, dayStart, dayEnd));
                }

                return new VehicleDayResponse(
                    v.Id, v.Plate, v.Description, v.VehicleType, v.CapacityTonnes, v.HomeBase, v.Status, blocks);
            })
            .ToList();

        var driverDays = drivers
            .Select(d => new DriverDayResponse(
                d.UserId,
                d.FullName,
                Initials(d.FullName),
                d.LicenceClass,
                d.LicenceExpiry,
                d.LicenceValidOn(date),
                trips.Where(t => t.DriverUserId == d.UserId).Select(t => t.Booking).ToList()))
            .ToList();

        var mechanicDays = mechanics
            .Select(m =>
            {
                var held = trips.Where(t => t.MechanicUserId == m.UserId).ToList();
                return new MechanicDayResponse(
                    m.UserId,
                    m.FullName,
                    Initials(m.FullName),
                    PeakOverlap(held.Select(t => (t.Booking.Start, t.Booking.End))),
                    held.Select(t => t.Booking).ToList());
            })
            .ToList();

        return new AvailabilityDayResponse(
            date,
            dayStart,
            dayEnd,
            (int)bookings.Buffer.TotalMinutes,
            bookings.MaxTripsPerMechanic,
            vehicleDays,
            driverDays,
            mechanicDays);
    }

    private sealed record DayTrip(Guid? VehicleId, Guid? DriverUserId, Guid? MechanicUserId, DayBookingResponse Booking);

    /// <summary>
    /// Trips whose real window touches the day. The database filter is wide (planned or actual times); the exact window
    /// is worked out per trip, then trips that don't overlap the day are dropped.
    /// </summary>
    private async Task<List<DayTrip>> LoadTripsAsync(
        DateTimeOffset dayStart, DateTimeOffset dayEnd, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var rows = await db.Trips.AsNoTracking()
            .Where(t => HoldingStatuses.Contains(t.Status))
            .Where(t => t.PlannedStart < dayEnd || (t.StartedAt != null && t.StartedAt < dayEnd))
            .Where(t => t.PlannedEnd > dayStart
                        || t.Status == TripStatus.InProgress
                        || (t.CompletedAt != null && t.CompletedAt > dayStart))
            .OrderBy(t => t.PlannedStart)
            .Select(t => new
            {
                t.TripNumber, t.Status, t.PlannedStart, t.PlannedEnd, t.StartedAt, t.CompletedAt,
                t.VehicleId, t.DriverUserId, t.MechanicUserId,
            })
            .ToListAsync(cancellationToken);

        var result = new List<DayTrip>();
        foreach (var row in rows)
        {
            var (start, end) = Window(row.Status, row.PlannedStart, row.PlannedEnd, row.StartedAt, row.CompletedAt, now);
            if (start >= dayEnd || end <= dayStart)
            {
                continue;
            }

            var booking = Block(TripKind, row.TripNumber, row.TripNumber, row.Status, start, end, dayStart, dayEnd);
            result.Add(new DayTrip(row.VehicleId, row.DriverUserId, row.MechanicUserId, booking));
        }

        return result;
    }

    /// <summary>
    /// When a trip really holds its vehicle and people: the planned window, from the actual start once started; an
    /// in-progress trip that runs late holds them until now (as in <see cref="TripBookings"/>); a completed trip until
    /// it was completed.
    /// </summary>
    internal static (DateTimeOffset Start, DateTimeOffset End) Window(
        TripStatus status,
        DateTimeOffset plannedStart,
        DateTimeOffset plannedEnd,
        DateTimeOffset? startedAt,
        DateTimeOffset? completedAt,
        DateTimeOffset now)
    {
        var start = startedAt ?? plannedStart;
        var end = status switch
        {
            TripStatus.InProgress => plannedEnd > now ? plannedEnd : now,
            TripStatus.Completed => completedAt ?? plannedEnd,
            _ => plannedEnd,
        };

        return (start, end > start ? end : start);
    }

    private static DayBookingResponse Block(
        string kind, string label, string? tripNumber, TripStatus? status,
        DateTimeOffset start, DateTimeOffset end, DateTimeOffset dayStart, DateTimeOffset dayEnd) =>
        new(kind, label, tripNumber, status, start, end, ClockTime(start, dayStart, dayEnd), ClockTime(end, dayStart, dayEnd));

    /// <summary>Sri Lankan "HH:mm" of an instant, clipped to the day: "00:00" before it, "24:00" after it.</summary>
    internal static string ClockTime(DateTimeOffset instant, DateTimeOffset dayStart, DateTimeOffset dayEnd)
    {
        if (instant <= dayStart)
        {
            return "00:00";
        }

        if (instant >= dayEnd)
        {
            return "24:00";
        }

        return TimeZoneInfo.ConvertTime(instant, LocalTime.Zone).ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>The most intervals open at the same moment (an interval ending exactly when another starts doesn't count).</summary>
    internal static int PeakOverlap(IEnumerable<(DateTimeOffset Start, DateTimeOffset End)> intervals)
    {
        var edges = intervals
            .SelectMany(i => new[] { (At: i.Start, Delta: 1), (At: i.End, Delta: -1) })
            .OrderBy(e => e.At)
            .ThenBy(e => e.Delta); // close before open at the same instant

        int open = 0, peak = 0;
        foreach (var edge in edges)
        {
            open += edge.Delta;
            peak = Math.Max(peak, open);
        }

        return peak;
    }

    /// <summary>"Ruwan Silva" → "RS", "Madonna" → "M".</summary>
    internal static string Initials(string fullName) =>
        string.Concat(fullName
                .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Take(2)
                .Select(part => char.ToUpperInvariant(part[0])));

    private static string? WorkshopLabel(VehicleStatus status) => status switch
    {
        VehicleStatus.UnderMaintenance => "Service",
        VehicleStatus.OutOfService => "Out of service",
        _ => null,
    };
}
