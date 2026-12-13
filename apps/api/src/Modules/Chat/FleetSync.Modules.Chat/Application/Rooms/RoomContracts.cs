using FleetSync.Modules.Chat.Domain;

namespace FleetSync.Modules.Chat.Application.Rooms;

/// <summary>
/// One order's chat room as the signed-in user sees it (GET /api/chat/rooms, GET /api/chat/rooms/{orderNumber}).
/// <see cref="OrderStatus"/> and <see cref="TripStatus"/> use the Orders and Trips modules' values, so they are strings here.
/// </summary>
internal sealed record ChatRoomResponse(
    Guid OrderId,
    string OrderNumber,
    Guid? TripId,
    string? TripNumber,
    string CustomerName,
    string Route,
    string OrderStatus,
    string? TripStatus,
    bool IsReadOnly,
    int UnreadCount,
    IReadOnlyDictionary<Guid, int> ThreadUnread,
    ChatLastMessage? LastMessage,
    IReadOnlyList<ChatRoomParticipant> Participants);

/// <summary>
/// Someone the user may message in the room, listed with the room so clients don't ask for participants once per room.
/// GET .../participants still gives the detail line and phone numbers.
/// </summary>
internal sealed record ChatRoomParticipant(Guid UserId, string Name, ChatRole Role);

/// <summary>The latest message in any of the user's threads in a room.</summary>
internal sealed record ChatLastMessage(
    Guid ParticipantId,
    Guid? SenderId,
    string SenderName,
    string Text,
    DateTimeOffset SentAt);

/// <summary>GET /api/chat/rooms — latest activity first; pageSize default 20, max 100.</summary>
internal sealed record ChatRoomPage(
    IReadOnlyList<ChatRoomResponse> Items,
    int Page,
    int PageSize,
    int TotalCount);

/// <summary>
/// Someone the user may message in a room (GET /api/chat/rooms/{orderNumber}/participants).
/// <see cref="Phone"/> is only sent to a coordinator.
/// </summary>
internal sealed record ChatParticipantResponse(
    Guid UserId,
    string Name,
    ChatRole Role,
    string Detail,
    string? Phone);
