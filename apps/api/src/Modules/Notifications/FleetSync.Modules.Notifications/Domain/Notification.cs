using FleetSync.Modules.Notifications.Contracts;

namespace FleetSync.Modules.Notifications.Domain;

/// <summary>One in-app notification for one user (DI-20). Unread while <see cref="ReadAt"/> is null.</summary>
internal sealed class Notification
{
    // Required by EF Core.
    private Notification()
    {
    }

    public Notification(Guid recipientUserId, NotificationType type, string title, string body, NotificationData data, DateTimeOffset createdAt)
    {
        Id = Guid.CreateVersion7();
        RecipientUserId = recipientUserId;
        Type = type;
        Title = title;
        Body = body;
        Data = data;
        CreatedAt = createdAt;
    }

    public Guid Id { get; private set; }

    /// <summary>The identity user id (JWT sub). No foreign key: modules never link to another module's tables.</summary>
    public Guid RecipientUserId { get; private set; }

    public NotificationType Type { get; private set; }

    public string Title { get; private set; } = string.Empty;

    public string Body { get; private set; } = string.Empty;

    /// <summary>Ids to open the subject (trip, order, chat thread); stored as jsonb.</summary>
    public NotificationData Data { get; private set; } = new();

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? ReadAt { get; private set; }

    /// <summary>Marks the notification read; reading it again keeps the first time.</summary>
    public void MarkRead(DateTimeOffset now) => ReadAt ??= now;
}
