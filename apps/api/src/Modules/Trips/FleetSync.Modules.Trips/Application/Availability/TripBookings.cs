using FleetSync.Modules.Trips.Domain;
using FleetSync.Modules.Trips.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace FleetSync.Modules.Trips.Application.Availability;

/// <summary>An active trip that holds a vehicle, a driver and a mechanic during its window.</summary>
internal sealed record Booking(
    Guid TripId, string TripNumber, Guid? VehicleId, Guid? DriverUserId, Guid? MechanicUserId);

/// <summary>
/// Which active trips overlap a window (trips-availability-plan.md §5), and the locks that stop two coordinators booking
/// the same driver, vehicle or mechanic at once (FR-TRIP-003).
/// </summary>
internal sealed class TripBookings(TripsDbContext db, IOptions<TripsOptions> options, TimeProvider clock)
{
    /// <summary>Lock name spaces, so a vehicle and a person can never share a lock key by chance.</summary>
    internal enum Resource
    {
        Vehicle = 1,
        Driver = 2,
        Mechanic = 3,
    }

    public TimeSpan Buffer => TimeSpan.FromMinutes(options.Value.TurnaroundMinutes);

    public int MaxTripsPerMechanic => options.Value.MaxTripsPerMechanic;

    /// <summary>
    /// Active trips (assigned or in progress) whose window plus the turnaround buffer overlaps
    /// [<paramref name="start"/>, <paramref name="end"/> + buffer). An in-progress trip that runs past its planned end
    /// stays busy until now: it hasn't completed yet.
    /// </summary>
    public async Task<IReadOnlyList<Booking>> OverlappingAsync(
        DateTimeOffset start, DateTimeOffset end, Guid? excludeTripId, CancellationToken cancellationToken)
    {
        var buffer = Buffer;
        var now = clock.GetUtcNow();
        var windowEnd = end + buffer;
        var windowStartLessBuffer = start - buffer;

        return await db.Trips.AsNoTracking()
            .Where(t => t.Status == TripStatus.Assigned || t.Status == TripStatus.InProgress)
            .Where(t => excludeTripId == null || t.Id != excludeTripId)
            .Where(t => t.PlannedStart < windowEnd)
            .Where(t => (t.Status == TripStatus.InProgress && t.PlannedEnd < now ? now : t.PlannedEnd) > windowStartLessBuffer)
            .OrderBy(t => t.PlannedStart)
            .Select(t => new Booking(t.Id, t.TripNumber, t.VehicleId, t.DriverUserId, t.MechanicUserId))
            .ToListAsync(cancellationToken);
    }

    /// <summary>
    /// Takes a PostgreSQL transaction-level advisory lock per resource (released at commit or rollback). Call inside the
    /// transaction, before re-checking the overlap: a second coordinator waits here, then sees the first one's trip.
    /// Keys are taken in sorted order so two requests never wait on each other.
    /// </summary>
    public async Task LockAsync(IEnumerable<(Resource Kind, Guid Id)> resources, CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("Advisory locks for trips must be taken inside a transaction.");
        }

        foreach (var key in resources.Select(r => LockKey(r.Kind, r.Id)).Distinct().Order())
        {
            await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({key})", cancellationToken);
        }
    }

    /// <summary>A 64-bit lock key from the resource kind and its GUID.</summary>
    internal static long LockKey(Resource kind, Guid id)
    {
        Span<byte> bytes = stackalloc byte[16];
        id.TryWriteBytes(bytes);
        var mixed = BitConverter.ToInt64(bytes[..8]) ^ BitConverter.ToInt64(bytes[8..]);

        // The top byte carries the kind, so the three name spaces never collide with each other.
        return (mixed & 0x00FF_FFFF_FFFF_FFFFL) | ((long)kind << 56);
    }
}
