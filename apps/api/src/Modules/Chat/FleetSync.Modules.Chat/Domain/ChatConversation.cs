namespace FleetSync.Modules.Chat.Domain;

/// <summary>
/// One 1-to-1 thread between two people about one order (chat-module-plan.md §2, DI-37). Created on the first message.
/// The two user ids are stored sorted (<see cref="UserLowId"/> &lt; <see cref="UserHighId"/>), so A→B and B→A are the
/// same row, and a unique index on (OrderId, UserLowId, UserHighId) stops a duplicate thread even when both people
/// send their first message at the same moment.
/// </summary>
internal sealed class ChatConversation
{
    // Required by EF Core.
    private ChatConversation()
    {
    }

    public ChatConversation(Guid orderId, string orderNumber, Guid userId, Guid otherUserId, DateTimeOffset now)
    {
        if (userId == otherUserId)
        {
            throw new ArgumentException("A conversation needs two different people.", nameof(otherUserId));
        }

        Id = Guid.CreateVersion7();
        OrderId = orderId;
        OrderNumber = orderNumber;
        (UserLowId, UserHighId) = Pair(userId, otherUserId);
        CreatedAt = now;
    }

    public Guid Id { get; private set; }

    /// <summary>The order this thread is about. No foreign key: Orders' tables belong to that module (ADR-0002).</summary>
    public Guid OrderId { get; private set; }

    /// <summary>The room id clients use (ORD-1053), kept so messages can be returned without asking Orders.</summary>
    public string OrderNumber { get; private set; } = string.Empty;

    public Guid UserLowId { get; private set; }

    public Guid UserHighId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>
    /// The pair in stored order. Any consistent order works; we only ever compare for equality in SQL,
    /// so it doesn't matter that .NET and PostgreSQL sort GUIDs differently.
    /// </summary>
    public static (Guid Low, Guid High) Pair(Guid a, Guid b) => a.CompareTo(b) < 0 ? (a, b) : (b, a);

    public bool Includes(Guid userId) => userId == UserLowId || userId == UserHighId;

    /// <summary>The other person in the thread, from <paramref name="userId"/>'s point of view.</summary>
    public Guid OtherThan(Guid userId) => userId == UserLowId ? UserHighId : UserLowId;
}
