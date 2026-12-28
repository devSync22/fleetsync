using FleetSync.Modules.Chat.Domain;

namespace FleetSync.Modules.Chat.Application.Messages;

/// <summary>
/// Body of POST /api/chat/rooms/{orderNumber}/threads/{participantId}/messages.
/// Reusing a <see cref="ClientMessageId"/> returns the stored message instead of a duplicate (safe retry).
/// Text: trimmed, 1–1000 characters.
/// </summary>
internal sealed record SendChatMessageRequest(Guid ClientMessageId, string Text);

/// <summary>A message in a 1-to-1 thread. <see cref="SenderId"/> is null for event messages.</summary>
internal sealed record ChatMessageResponse(
    Guid Id,
    Guid? ClientMessageId,
    string OrderNumber,
    Guid ThreadId,
    Guid? SenderId,
    ChatMessageKind Kind,
    string Text,
    DateTimeOffset SentAt,
    ChatMessageStatus Status);

/// <summary>GET …/threads/{participantId}/messages?before=&amp;pageSize= — oldest first; <see cref="HasMore"/> = older messages exist.</summary>
internal sealed record ChatMessagePage(IReadOnlyList<ChatMessageResponse> Items, bool HasMore);
