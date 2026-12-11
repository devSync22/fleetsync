using FleetSync.Modules.Chat.Application.Messages;
using FleetSync.Modules.Chat.Application.Participants;
using FleetSync.Modules.Chat.Application.Realtime;
using FleetSync.Modules.Chat.Application.Rooms;
using FleetSync.Modules.Chat.Domain;
using FleetSync.Modules.Chat.Infrastructure.Persistence;
using FleetSync.Modules.Notifications.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace FleetSync.Modules.Chat.Application;

/// <summary>Returned by <see cref="ChatService.SendAsync"/>: Created = false when the clientMessageId was already used.</summary>
internal sealed record SentChatMessage(ChatMessageResponse Message, bool Created);

/// <summary>
/// Rooms, threads and messages for the signed-in user (chat-module-plan.md §2–§4). Every call starts with the room:
/// an order the user isn't on is "not found", never "forbidden", so nobody learns which orders exist.
/// </summary>
internal sealed partial class ChatService(
    ChatDbContext db,
    IChatParticipantResolver orders,
    INotificationSender notifications,
    ChatEvents events,
    TimeProvider clock,
    ILogger<ChatService> logger)
{
    private const int MaxPageSize = 100;

    /// <summary>A notification shows a preview, not the whole message (up to 1,000 characters).</summary>
    public const int NotificationBodyLength = 100;

    public async Task<ChatRoomPage> ListRoomsAsync(Guid userId, string? search, int page, int pageSize, CancellationToken cancellationToken)
    {
        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 1, MaxPageSize);

        // shortcut: search, sort and paging run in memory over the user's orders; move them into SQL with the real resolver if users get hundreds of orders.
        var mine = await orders.OrdersForUserAsync(userId, cancellationToken);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            mine = mine.Where(o => new[] { o.OrderNumber, o.TripNumber, o.CustomerName, o.Route }
                .Any(field => field?.Contains(term, StringComparison.OrdinalIgnoreCase) == true)).ToList();
        }

        var threads = await ThreadSummariesAsync(userId, mine.Select(o => o.OrderId).ToList(), cancellationToken);
        var rooms = mine.Select(o => ToRoom(o, userId, threads))
            .OrderByDescending(r => r.LastMessage?.SentAt)
            .ThenBy(r => r.OrderNumber, StringComparer.Ordinal)
            .ToList();

        return new ChatRoomPage(rooms.Skip((page - 1) * pageSize).Take(pageSize).ToList(), page, pageSize, rooms.Count);
    }

    public async Task<ChatResult<ChatRoomResponse>> GetRoomAsync(Guid userId, string orderNumber, CancellationToken cancellationToken)
    {
        var room = await FindRoomAsync(userId, orderNumber, cancellationToken);
        if (!room.IsSuccess)
        {
            return room.Error;
        }

        var order = room.Value.Order;
        return ToRoom(order, userId, await ThreadSummariesAsync(userId, [order.OrderId], cancellationToken));
    }

    /// <summary>Only the people the user may message (a customer sees just the coordinator).</summary>
    public async Task<ChatResult<IReadOnlyList<ChatParticipantResponse>>> ListParticipantsAsync(
        Guid userId, string orderNumber, CancellationToken cancellationToken)
    {
        var room = await FindRoomAsync(userId, orderNumber, cancellationToken);
        if (!room.IsSuccess)
        {
            return room.Error;
        }

        var (order, me) = room.Value;
        return order.Members
            .Where(m => MayMessage(order, me, m.UserId))
            .Select(m => new ChatParticipantResponse(
                m.UserId,
                m.Name,
                m.Role,
                m.Detail,
                // Phone numbers only go to a coordinator, and only for customers and drivers (plan §4).
                me.Role == ChatRole.Coordinator && m.Role is ChatRole.Customer or ChatRole.Driver ? m.Phone : null))
            .ToList();
    }

    /// <summary>A page of the thread, oldest first; <paramref name="before"/> = load messages older than that one.</summary>
    public async Task<ChatResult<ChatMessagePage>> ListMessagesAsync(
        Guid userId, string orderNumber, Guid participantId, Guid? before, int pageSize, CancellationToken cancellationToken)
    {
        var room = await FindRoomAsync(userId, orderNumber, cancellationToken);
        if (!room.IsSuccess)
        {
            return room.Error;
        }

        var (thread, error) = await FindThreadAsync(room.Value.Order, room.Value.Me, participantId, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        if (thread is null)
        {
            return new ChatMessagePage([], HasMore: false);
        }

        pageSize = Math.Clamp(pageSize, 1, MaxPageSize);
        var query = db.Messages.Where(m => m.ConversationId == thread.Id);

        if (before is { } beforeId)
        {
            var cursor = await db.Messages
                .Where(m => m.ConversationId == thread.Id && m.Id == beforeId)
                .Select(m => new { m.SentAt, m.Id })
                .FirstOrDefaultAsync(cancellationToken);
            if (cursor is null)
            {
                return ChatErrors.Validation("before", "That message isn't in this thread.");
            }

            // Keyset paging on (SentAt, Id): stable even if two messages share a timestamp.
            query = query.Where(m => EF.Functions.LessThan(ValueTuple.Create(m.SentAt, m.Id), ValueTuple.Create(cursor.SentAt, cursor.Id)));
        }

        // One extra row tells us whether older messages exist.
        var newestFirst = await query
            .OrderByDescending(m => m.SentAt).ThenByDescending(m => m.Id)
            .Take(pageSize + 1)
            .ToListAsync(cancellationToken);

        var items = newestFirst.Take(pageSize).Reverse().Select(m => ToResponse(m, thread.OrderNumber)).ToList();
        return new ChatMessagePage(items, HasMore: newestFirst.Count > pageSize);
    }

    public async Task<ChatResult<SentChatMessage>> SendAsync(
        Guid userId, string orderNumber, Guid participantId, SendChatMessageRequest request, CancellationToken cancellationToken)
    {
        var room = await FindRoomAsync(userId, orderNumber, cancellationToken);
        if (!room.IsSuccess)
        {
            return room.Error;
        }

        var (order, me) = room.Value;

        var text = request.Text?.Trim() ?? string.Empty;
        if (request.ClientMessageId == Guid.Empty)
        {
            return ChatErrors.Validation("clientMessageId", "A clientMessageId is required.");
        }

        if (text.Length is 0 or > ChatMessage.MaxTextLength)
        {
            return ChatErrors.Validation("text", $"Write a message of 1 to {ChatMessage.MaxTextLength} characters.");
        }

        // A retry ("Tap to retry") returns what was stored the first time, even if the room has closed since.
        if (await FindSentAsync(userId, request.ClientMessageId, cancellationToken) is { } stored)
        {
            return new SentChatMessage(stored, Created: false);
        }

        if (order.IsReadOnly)
        {
            return ChatErrors.RoomClosed;
        }

        if (!order.HasCoordinator)
        {
            return ChatErrors.NoCoordinator;
        }

        if (!MayMessage(order, me, participantId))
        {
            return ChatErrors.ParticipantNotAllowed;
        }

        var thread = await FindConversationAsync(order.OrderId, userId, participantId, cancellationToken)
                     ?? await CreateConversationAsync(order, userId, participantId, cancellationToken);

        var message = new ChatMessage(thread.Id, userId, request.ClientMessageId, text, clock.GetUtcNow());
        db.Messages.Add(message);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            // The same retry arrived twice at once and the other request stored it.
            db.ChangeTracker.Clear();
            return new SentChatMessage((await FindSentAsync(userId, request.ClientMessageId, cancellationToken))!, Created: false);
        }

        // Only after the save succeeded, and never for a retry (the first request already notified and pushed it).
        await NotifyRecipientAsync(order, me, participantId, thread.Id, text);

        var response = ToResponse(message, order.OrderNumber);
        await events.MessageReceivedAsync(response, userId, participantId);

        return new SentChatMessage(response, Created: true);
    }

    /// <summary>
    /// The recipient's chat-message notification (in-app + push; their "chatMessages" switch applies). The data names the
    /// room and the sender, which is what both apps need to open the thread. A failure is logged and never fails the send:
    /// the message is already saved.
    /// </summary>
    private async Task NotifyRecipientAsync(ChatOrder order, ChatMember sender, Guid recipientId, Guid threadId, string text)
    {
        try
        {
            // No request CancellationToken: the message is saved, so the notification should go out even if the caller hangs up.
            await notifications.SendAsync(new NotificationRequest(
                [recipientId],
                NotificationType.ChatMessage,
                $"New message from {sender.Name}",
                Preview(text),
                new NotificationData(order.TripId, order.TripNumber, order.OrderId, order.OrderNumber, threadId, ParticipantId: sender.UserId),
                NotificationChannels.InApp | NotificationChannels.Push));
        }
        catch (Exception exception)
        {
            LogNotifyFailed(exception, order.OrderNumber);
        }
    }

    /// <summary>The text cut to <see cref="NotificationBodyLength"/> characters with "…", never splitting an emoji.</summary>
    internal static string Preview(string text)
    {
        if (text.Length <= NotificationBodyLength)
        {
            return text;
        }

        var cut = NotificationBodyLength - 1;
        if (char.IsHighSurrogate(text[cut - 1]))
        {
            cut--;
        }

        return text[..cut].TrimEnd() + "…";
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not create the chat-message notification for {OrderNumber}; the message is saved.")]
    private partial void LogNotifyFailed(Exception exception, string orderNumber);

    /// <summary>Marks the participant's messages to the user as seen. Allowed in read-only rooms: it's reading, not sending.</summary>
    public async Task<ChatResult<bool>> MarkSeenAsync(Guid userId, string orderNumber, Guid participantId, CancellationToken cancellationToken)
    {
        var room = await FindRoomAsync(userId, orderNumber, cancellationToken);
        if (!room.IsSuccess)
        {
            return room.Error;
        }

        var (thread, error) = await FindThreadAsync(room.Value.Order, room.Value.Me, participantId, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        if (thread is not null)
        {
            var now = clock.GetUtcNow();
            // The ids first: MessagesSeen tells the author which messages were read.
            var seenIds = await db.Messages
                .Where(m => m.ConversationId == thread.Id && m.SenderId == participantId && m.SeenAt == null)
                .Select(m => m.Id)
                .ToListAsync(cancellationToken);

            if (seenIds.Count > 0)
            {
                await db.Messages
                    .Where(m => seenIds.Contains(m.Id) && m.SeenAt == null)
                    .ExecuteUpdateAsync(set => set.SetProperty(m => m.SeenAt, (DateTimeOffset?)now), cancellationToken);

                await events.MessagesSeenAsync(participantId, new MessagesSeenEvent(thread.OrderNumber, thread.Id, userId, seenIds, now));
            }
        }

        return true;
    }

    private async Task<ChatResult<(ChatOrder Order, ChatMember Me)>> FindRoomAsync(
        Guid userId, string orderNumber, CancellationToken cancellationToken)
    {
        var order = await orders.FindOrderAsync(orderNumber, cancellationToken);
        return order?.Member(userId) is { } me ? (order, me) : ChatErrors.RoomNotFound;
    }

    /// <summary>
    /// The existing thread with <paramref name="participantId"/> (still readable after a driver or mechanic is reassigned),
    /// or none yet when the pair may chat; otherwise not allowed.
    /// </summary>
    private async Task<(ChatConversation? Thread, ChatError? Error)> FindThreadAsync(
        ChatOrder order, ChatMember me, Guid participantId, CancellationToken cancellationToken)
    {
        if (participantId != me.UserId
            && await FindConversationAsync(order.OrderId, me.UserId, participantId, cancellationToken) is { } thread)
        {
            return (thread, null);
        }

        return MayMessage(order, me, participantId) ? (null, null) : (null, ChatErrors.ParticipantNotAllowed);
    }

    /// <summary>The other person is on the order now, isn't the user, and the pair is allowed (DI-21).</summary>
    private static bool MayMessage(ChatOrder order, ChatMember me, Guid participantId) =>
        participantId != me.UserId
        && order.Member(participantId) is { } other
        && ChatRules.CanMessage(me.Role, other.Role);

    private Task<ChatConversation?> FindConversationAsync(Guid orderId, Guid userId, Guid otherUserId, CancellationToken cancellationToken)
    {
        var (low, high) = ChatConversation.Pair(userId, otherUserId);
        return db.Conversations.FirstOrDefaultAsync(
            c => c.OrderId == orderId && c.UserLowId == low && c.UserHighId == high, cancellationToken);
    }

    private async Task<ChatConversation> CreateConversationAsync(ChatOrder order, Guid userId, Guid otherUserId, CancellationToken cancellationToken)
    {
        var thread = new ChatConversation(order.OrderId, order.OrderNumber, userId, otherUserId, clock.GetUtcNow());
        db.Conversations.Add(thread);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return thread;
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            // The other person started the same thread at the same moment (DI-37 unique index): use theirs.
            db.ChangeTracker.Clear();
            return (await FindConversationAsync(order.OrderId, userId, otherUserId, cancellationToken))!;
        }
    }

    private async Task<ChatMessageResponse?> FindSentAsync(Guid userId, Guid clientMessageId, CancellationToken cancellationToken)
    {
        var row = await (
                from m in db.Messages
                join c in db.Conversations on m.ConversationId equals c.Id
                where m.SenderId == userId && m.ClientMessageId == clientMessageId
                select new { Message = m, c.OrderNumber })
            .FirstOrDefaultAsync(cancellationToken);

        return row is null ? null : ToResponse(row.Message, row.OrderNumber);
    }

    private sealed record LastMessageRow(Guid? SenderId, string Text, DateTimeOffset SentAt);

    private sealed record ThreadSummary(Guid OrderId, Guid OtherUserId, int Unread, LastMessageRow? Last);

    /// <summary>One query for all the user's threads on these orders: unread count and latest message per thread.</summary>
    private Task<List<ThreadSummary>> ThreadSummariesAsync(Guid userId, List<Guid> orderIds, CancellationToken cancellationToken) =>
        db.Conversations
            .Where(c => orderIds.Contains(c.OrderId) && (c.UserLowId == userId || c.UserHighId == userId))
            .Select(c => new ThreadSummary(
                c.OrderId,
                c.UserLowId == userId ? c.UserHighId : c.UserLowId,
                db.Messages.Count(m => m.ConversationId == c.Id && m.SenderId != null && m.SenderId != userId && m.SeenAt == null),
                db.Messages
                    .Where(m => m.ConversationId == c.Id)
                    .OrderByDescending(m => m.SentAt)
                    .Select(m => new LastMessageRow(m.SenderId, m.Text, m.SentAt))
                    .FirstOrDefault()))
            .ToListAsync(cancellationToken);

    private static ChatRoomResponse ToRoom(ChatOrder order, Guid userId, List<ThreadSummary> allThreads)
    {
        // The same people as GET .../participants (only those the user may message), without details or phones.
        var me = order.Member(userId)!;
        var participants = order.Members
            .Where(m => MayMessage(order, me, m.UserId))
            .Select(m => new ChatRoomParticipant(m.UserId, m.Name, m.Role))
            .ToList();

        var threads = allThreads.Where(t => t.OrderId == order.OrderId).ToList();
        var latest = threads.Where(t => t.Last is not null).MaxBy(t => t.Last!.SentAt);

        var lastMessage = latest?.Last is { } last
            ? new ChatLastMessage(latest.OtherUserId, last.SenderId, SenderName(order, last.SenderId), last.Text, last.SentAt)
            : null;

        return new ChatRoomResponse(
            order.OrderId,
            order.OrderNumber,
            order.TripId,
            order.TripNumber,
            order.CustomerName,
            order.Route,
            order.OrderStatus,
            order.TripStatus,
            order.IsReadOnly,
            threads.Sum(t => t.Unread),
            threads.ToDictionary(t => t.OtherUserId, t => t.Unread),
            lastMessage,
            participants);
    }

    /// <summary>Event messages have no sender; someone reassigned off the order is no longer a member.</summary>
    private static string SenderName(ChatOrder order, Guid? senderId) =>
        senderId is null ? string.Empty : order.Member(senderId.Value)?.Name ?? "Former participant";

    private static ChatMessageResponse ToResponse(ChatMessage m, string orderNumber) =>
        new(m.Id, m.ClientMessageId, orderNumber, m.ConversationId, m.SenderId, m.Kind, m.Text, m.SentAt, m.Status);

    private static bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };
}
