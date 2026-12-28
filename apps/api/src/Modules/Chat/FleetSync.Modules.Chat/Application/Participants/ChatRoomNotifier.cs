using FleetSync.Modules.Chat.Application.Realtime;
using FleetSync.Modules.Orders.Contracts;
using FleetSync.Modules.Trips.Contracts;
using Microsoft.Extensions.Logging;

namespace FleetSync.Modules.Chat.Application.Participants;

/// <summary>
/// Sends RoomUpdated (plan §5) when an order or its trip changes, reading the room from the contracts; nothing is stored
/// (DI-45). Orders and Trips publish these events after the change is committed. A failure is logged here and never
/// thrown: the order or trip is already saved, and clients catch up when they reload.
/// CargoPickedUp and TripDelivered change neither the statuses nor the people, so they aren't handled.
/// </summary>
internal sealed partial class ChatRoomNotifier(
    IChatParticipantResolver rooms,
    ChatEvents events,
    ILogger<ChatRoomNotifier> logger)
    : ITripEventHandler<TripAssigned>, ITripEventHandler<TripUpdated>, ITripEventHandler<TripStarted>,
        ITripEventHandler<TripCompleted>, ITripEventHandler<TripCancelled>, IOrderEventHandler<OrderStatusChanged>
{
    // The tokens are ignored on purpose: the change is committed, so the push should go out even if the caller hangs up.
    public Task HandleAsync(TripAssigned e, CancellationToken cancellationToken) => NotifyAsync(e.OrderNumber);

    // The driver or mechanic taken off the trip is told too: their reload drops the room.
    public Task HandleAsync(TripUpdated e, CancellationToken cancellationToken) =>
        NotifyAsync(e.OrderNumber, e.PreviousDriverUserId, e.PreviousMechanicUserId);

    public Task HandleAsync(TripStarted e, CancellationToken cancellationToken) => NotifyAsync(e.OrderNumber);

    public Task HandleAsync(TripCompleted e, CancellationToken cancellationToken) => NotifyAsync(e.OrderNumber);

    public Task HandleAsync(TripCancelled e, CancellationToken cancellationToken) => NotifyAsync(e.OrderNumber);

    // Placed (the customer's new room), quoted (the coordinator joins), accepted, declined, quotation expired.
    public Task HandleAsync(OrderStatusChanged e, CancellationToken cancellationToken) => NotifyAsync(e.OrderNumber);

    private async Task NotifyAsync(string orderNumber, params Guid?[] removed)
    {
        try
        {
            var room = await rooms.FindOrderAsync(orderNumber, CancellationToken.None);
            if (room is null)
            {
                LogOrderNotFound(orderNumber);
                return;
            }

            var userIds = room.Members.Select(m => m.UserId).Union(removed.OfType<Guid>()).ToList();
            await events.RoomUpdatedAsync(room.OrderNumber, room.OrderStatus, room.TripStatus, userIds);
        }
        catch (Exception exception)
        {
            LogFailed(exception, orderNumber);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "No order {OrderNumber}; no RoomUpdated was sent.")]
    private partial void LogOrderNotFound(string orderNumber);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not send RoomUpdated for {OrderNumber}; clients catch up when they reload.")]
    private partial void LogFailed(Exception exception, string orderNumber);
}
