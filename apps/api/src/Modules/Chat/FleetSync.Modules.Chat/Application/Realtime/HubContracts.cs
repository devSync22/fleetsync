using FleetSync.Modules.Chat.Application.Messages;
using Microsoft.AspNetCore.SignalR;

namespace FleetSync.Modules.Chat.Application.Realtime;

/// <summary>
/// The SignalR hub, its path and the server → client event names. It has no public methods on purpose: clients can only
/// listen. Sending and "seen" go through the REST endpoints, the single write path.
/// </summary>
internal sealed class ChatHub : Hub
{
    public const string Path = "/api/chat/hub";

    public const string MessageReceived = nameof(MessageReceived);
    public const string MessagesSeen = nameof(MessagesSeen);
    public const string RoomUpdated = nameof(RoomUpdated);
}

/// <summary>A new message. <see cref="ParticipantId"/> is the other person from the receiver's point of view.</summary>
internal sealed record MessageReceivedEvent(
    string OrderNumber,
    Guid ThreadId,
    Guid ParticipantId,
    ChatMessageResponse Message);

/// <summary>Sent to the author when the other person has read their messages.</summary>
internal sealed record MessagesSeenEvent(
    string OrderNumber,
    Guid ThreadId,
    Guid ReaderId,
    IReadOnlyList<Guid> MessageIds,
    DateTimeOffset SeenAt);

/// <summary>Room status or members changed; clients reload the participants.</summary>
internal sealed record RoomUpdatedEvent(
    string OrderNumber,
    string OrderStatus,
    string? TripStatus,
    bool IsReadOnly);
