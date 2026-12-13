namespace FleetSync.Modules.Chat.Domain;

/// <summary>
/// One message in a thread. A thread has exactly two people, so a text message has exactly one recipient and
/// one <see cref="SeenAt"/> is the whole read state (DI-37).
/// </summary>
internal sealed class ChatMessage
{
    public const int MaxTextLength = 1000;

    // Required by EF Core.
    private ChatMessage()
    {
    }

    /// <summary>A text message written by <paramref name="senderId"/>. Text must already be trimmed and validated.</summary>
    public ChatMessage(Guid conversationId, Guid senderId, Guid clientMessageId, string text, DateTimeOffset now)
    {
        Id = Guid.CreateVersion7();
        ConversationId = conversationId;
        SenderId = senderId;
        ClientMessageId = clientMessageId;
        Kind = ChatMessageKind.Text;
        Text = text;
        // PostgreSQL keeps microseconds: round now so the 201 response shows the same time a later read returns.
        SentAt = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMicrosecond));
    }

    public Guid Id { get; private set; }

    public Guid ConversationId { get; private set; }

    /// <summary>Null for event messages (trip events shown as a notice; written by the Chat module itself).</summary>
    public Guid? SenderId { get; private set; }

    /// <summary>Made by the client; unique per sender, so resending the same one returns this message (safe retry).</summary>
    public Guid? ClientMessageId { get; private set; }

    public ChatMessageKind Kind { get; private set; }

    public string Text { get; private set; } = string.Empty;

    public DateTimeOffset SentAt { get; private set; }

    /// <summary>When the recipient opened the thread; null = not seen yet.</summary>
    public DateTimeOffset? SeenAt { get; private set; }

    public ChatMessageStatus Status => SeenAt is null ? ChatMessageStatus.Sent : ChatMessageStatus.Seen;
}
