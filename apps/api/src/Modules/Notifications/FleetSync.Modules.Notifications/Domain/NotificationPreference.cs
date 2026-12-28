using FleetSync.Modules.Notifications.Contracts;

namespace FleetSync.Modules.Notifications.Domain;

/// <summary>
/// A user's Profile switches (DI-34). No row means both are on. The switches decide which notifications the user
/// receives at all (team decision on KAN-349, replacing plan §5 "push only"): tripUpdates covers trip-*,
/// chatMessages covers chat-message; every other type is always delivered.
/// </summary>
internal sealed class NotificationPreference
{
    // Required by EF Core.
    private NotificationPreference()
    {
    }

    public NotificationPreference(Guid userId)
    {
        UserId = userId;
    }

    public Guid UserId { get; private set; }

    public bool TripUpdates { get; private set; } = true;

    public bool ChatMessages { get; private set; } = true;

    public void Update(bool tripUpdates, bool chatMessages)
    {
        TripUpdates = tripUpdates;
        ChatMessages = chatMessages;
    }

    public bool Allows(NotificationType type) => type switch
    {
        NotificationType.TripAssigned or NotificationType.TripUpdated
            or NotificationType.TripStarted or NotificationType.TripCancelled => TripUpdates,
        NotificationType.ChatMessage => ChatMessages,
        _ => true,
    };
}
