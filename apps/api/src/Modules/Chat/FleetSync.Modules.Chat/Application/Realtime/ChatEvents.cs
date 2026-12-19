using FleetSync.Modules.Chat.Application.Messages;
using FleetSync.Modules.Chat.Domain;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;

namespace FleetSync.Modules.Chat.Application.Realtime;

/// <summary>
/// Pushes hub events to users by id (the JWT "sub", see <see cref="SubUserIdProvider"/>), so every device of that user
/// receives them and nobody else does. Call only after the change is saved: a push failure is logged, never thrown,
/// so it can't turn a successful REST request into an error. Clients reload after a reconnect (plan §5).
/// </summary>
internal sealed partial class ChatEvents(IHubContext<ChatHub> hub, ILogger<ChatEvents> logger)
{
    /// <summary>To both people in the thread; each payload names the other person from that receiver's side.</summary>
    public async Task MessageReceivedAsync(ChatMessageResponse message, Guid senderId, Guid recipientId)
    {
        await PushAsync(recipientId, ChatHub.MessageReceived, new MessageReceivedEvent(message.OrderNumber, message.ThreadId, senderId, message));
        // The sender's other devices; the sending device ignores its own message by clientMessageId.
        await PushAsync(senderId, ChatHub.MessageReceived, new MessageReceivedEvent(message.OrderNumber, message.ThreadId, recipientId, message));
    }

    /// <summary>To the author of the messages the reader has just seen.</summary>
    public Task MessagesSeenAsync(Guid authorId, MessagesSeenEvent seen) => PushAsync(authorId, ChatHub.MessagesSeen, seen);

    /// <summary>
    /// The room's status or members changed (plan §5); clients reload the room list and participants. Sent to everyone
    /// in the room and to anyone just taken off it, whose reload then drops the room.
    /// </summary>
    public async Task RoomUpdatedAsync(string orderNumber, string orderStatus, string? tripStatus, IReadOnlyList<Guid> userIds)
    {
        var updated = new RoomUpdatedEvent(orderNumber, orderStatus, tripStatus, ChatRules.IsReadOnly(orderStatus, tripStatus));
        foreach (var userId in userIds)
        {
            await PushAsync(userId, ChatHub.RoomUpdated, updated);
        }
    }

    private async Task PushAsync(Guid userId, string eventName, object payload)
    {
        try
        {
            // No request CancellationToken: the change is saved, so the push should still go out if the caller hangs up.
            await hub.Clients.User(userId.ToString()).SendAsync(eventName, payload);
        }
        catch (Exception exception)
        {
            LogPushFailed(exception, eventName);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not push {EventName} over SignalR; clients catch up when they reload.")]
    private partial void LogPushFailed(Exception exception, string eventName);
}

/// <summary>
/// SignalR's user id is the JWT "sub" claim (the host keeps claim names as issued, so the default NameIdentifier lookup
/// finds nothing). App-wide: this is the one IUserIdProvider for every hub in the API.
/// </summary>
internal sealed class SubUserIdProvider : IUserIdProvider
{
    // Normalised like Guid.ToString(), so it matches the ids ChatEvents sends to.
    public string? GetUserId(HubConnectionContext connection) =>
        Guid.TryParse(connection.User.FindFirst("sub")?.Value, out var id) ? id.ToString() : null;
}
