using FleetSync.Modules.Chat.Application.Realtime;
using FleetSync.Modules.Chat.Domain;
using FleetSync.Modules.Chat.Infrastructure.Persistence;
using FleetSync.Modules.Orders.Contracts;
using FleetSync.Modules.Trips.Contracts;
using Microsoft.Extensions.Logging;

namespace FleetSync.Modules.Chat.Application.Participants;

/// <summary>
/// Keeps <see cref="ChatRoom"/> in step with the trip (chat-module-plan.md §2, DI-45). Trips publishes these events after
/// its change (and the matching order change) is committed; a failure here is logged by the Trips publisher and never
/// undoes the trip. When the room's status or members change, RoomUpdated goes to everyone in it, and to anyone just
/// taken off it, after the save.
/// </summary>
internal sealed partial class ChatRoomUpdater(
    ChatDbContext db,
    IOrdersForTrips orders,
    ChatEvents events,
    ILogger<ChatRoomUpdater> logger)
    : ITripEventHandler<TripAssigned>, ITripEventHandler<TripUpdated>, ITripEventHandler<TripStarted>,
        ITripEventHandler<CargoPickedUp>, ITripEventHandler<TripDelivered>, ITripEventHandler<TripCompleted>,
        ITripEventHandler<TripCancelled>
{
    private sealed record State(string OrderStatus, string TripStatus, Guid Customer, Guid? Coordinator, Guid? Driver, Guid? Mechanic);

    // The token is ignored on purpose: the trip is already committed, so the room should follow even if the caller hangs up.
    public Task HandleAsync(TripAssigned e, CancellationToken cancellationToken) =>
        ApplyAsync(e, "assigned", e.CoordinatorUserId, e.DriverUserId, e.MechanicUserId);

    // A reassignment doesn't change the trip's status.
    public Task HandleAsync(TripUpdated e, CancellationToken cancellationToken) =>
        ApplyAsync(e, null, e.CoordinatorUserId, e.DriverUserId, e.MechanicUserId);

    // The progress events carry no coordinator: a room first seen here (a trip assigned before chat listened) has none
    // until the next TripAssigned/TripUpdated (DI-45).
    public Task HandleAsync(TripStarted e, CancellationToken cancellationToken) =>
        ApplyAsync(e, "in-progress", null, e.DriverUserId, e.MechanicUserId);

    public Task HandleAsync(CargoPickedUp e, CancellationToken cancellationToken) =>
        ApplyAsync(e, "in-progress", null, e.DriverUserId, e.MechanicUserId);

    public Task HandleAsync(TripDelivered e, CancellationToken cancellationToken) =>
        ApplyAsync(e, "in-progress", null, e.DriverUserId, e.MechanicUserId);

    public Task HandleAsync(TripCompleted e, CancellationToken cancellationToken) =>
        ApplyAsync(e, "completed", null, e.DriverUserId, e.MechanicUserId);

    // CoordinatorUserId here is whoever cancelled, not necessarily the room's coordinator, so it is not used.
    public Task HandleAsync(TripCancelled e, CancellationToken cancellationToken) =>
        ApplyAsync(e, "cancelled", null, e.DriverUserId, e.MechanicUserId);

    /// <summary>A null person or status keeps what the room already has.</summary>
    private async Task ApplyAsync(ITripEvent e, string? tripStatus, Guid? coordinator, Guid? driver, Guid? mechanic)
    {
        // Read after the commit, so the order status is the one Orders just set in the trip's transaction.
        var facts = await orders.GetOrderFactsAsync(e.OrderId, CancellationToken.None);
        if (facts is null)
        {
            LogOrderNotFound(e.OrderNumber, e.TripNumber);
            return;
        }

        var room = await db.Rooms.FindAsync([e.OrderId], CancellationToken.None);
        var before = room is null ? null : StateOf(room);
        if (room is null)
        {
            // shortcut: two events for a new room at the same moment make the second insert fail (logged by Trips);
            // the driver's steps are sequential, so add a retry only if that shows up in the logs.
            room = new ChatRoom(e.OrderId, e.OrderNumber) { TripStatus = tripStatus ?? "assigned" };
            db.Rooms.Add(room);
        }

        room.TripId = e.TripId;
        room.TripNumber = e.TripNumber;
        room.CustomerUserId = facts.CustomerUserId;
        room.CustomerName = facts.CompanyName;
        room.OrderStatus = facts.Status;
        room.TripStatus = tripStatus ?? room.TripStatus;
        room.CoordinatorUserId = coordinator ?? room.CoordinatorUserId;
        room.DriverUserId = driver ?? room.DriverUserId;
        room.MechanicUserId = mechanic ?? room.MechanicUserId;

        if (before == StateOf(room))
        {
            return;
        }

        room.UpdatedAt = e.OccurredAt;
        await db.SaveChangesAsync(CancellationToken.None);

        var previousMembers = before is null ? [] : new[] { before.Customer, before.Coordinator, before.Driver, before.Mechanic }.OfType<Guid>();
        await events.RoomUpdatedAsync(
            room.OrderNumber, room.OrderStatus, room.TripStatus, room.MemberIds.Union(previousMembers).ToList());
    }

    private static State StateOf(ChatRoom r) =>
        new(r.OrderStatus, r.TripStatus, r.CustomerUserId, r.CoordinatorUserId, r.DriverUserId, r.MechanicUserId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "No order {OrderNumber} for trip {TripNumber}; its chat room was not updated.")]
    private partial void LogOrderNotFound(string orderNumber, string tripNumber);
}
