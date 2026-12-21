using FleetSync.Modules.Trips.Application.Common;
using FleetSync.Modules.Trips.Application.CoordinatorTrips;
using FleetSync.Modules.Trips.Contracts;
using FleetSync.Modules.Trips.Domain;
using FleetSync.Modules.Trips.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FleetSync.Modules.Trips.Application.ForChat;

/// <summary>The Trips side of <see cref="ITripsForChat"/> (DI-45): read-only queries on the module's own context.</summary>
internal sealed class TripsForChat(TripsDbContext db) : ITripsForChat
{
    public async Task<ChatTrip?> FindByOrderAsync(string orderNumber, CancellationToken cancellationToken = default)
    {
        var number = orderNumber.Trim().ToUpperInvariant();
        var trips = await db.Trips.AsNoTracking()
            .Include(t => t.Assignments)
            .Where(t => t.OrderNumber == number)
            .AsSplitQuery()
            .ToListAsync(cancellationToken);

        var current = trips
            .OrderBy(t => t.Status == TripStatus.Cancelled ? 1 : 0)
            .ThenByDescending(t => t.CreatedAt)
            .FirstOrDefault();
        return current is null ? null : ToChatTrip(current);
    }

    public async Task<IReadOnlyList<ChatTrip>> ListForUserAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        // Candidates in SQL; the coordinator rule (latest assignment) is applied below.
        var trips = await db.Trips.AsNoTracking()
            .Include(t => t.Assignments)
            .Where(t => t.DriverUserId == userId
                || t.MechanicUserId == userId
                || t.CreatedByUserId == userId
                || t.Assignments.Any(a => a.AssignedByUserId == userId))
            .AsSplitQuery()
            .ToListAsync(cancellationToken);

        return trips
            .Select(t => (Trip: t, Chat: ToChatTrip(t)))
            .Where(x => x.Chat.DriverUserId == userId || x.Chat.MechanicUserId == userId || x.Chat.CoordinatorUserId == userId)
            .OrderByDescending(x => x.Trip.PlannedStart)
            .Select(x => x.Chat)
            .ToList();
    }

    private static ChatTrip ToChatTrip(Trip trip) => new(
        trip.Id,
        trip.TripNumber,
        trip.OrderId,
        trip.OrderNumber,
        TripErrors.Kebab(trip.Status),
        TripNotifier.CoordinatorOf(trip),
        trip.DriverUserId,
        trip.MechanicUserId);
}
