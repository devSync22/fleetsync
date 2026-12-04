namespace FleetSync.Modules.Notifications.Contracts;

/// <summary>
/// How other modules notify users (notifications-module-plan.md §6). Sending never fails the caller's
/// business action: delivery problems are logged and the trip, order or message is still saved.
/// </summary>
public interface INotificationSender
{
    Task SendAsync(NotificationRequest request, CancellationToken cancellationToken = default);
}

/// <summary>One notification for one or more users.</summary>
public sealed record NotificationRequest(
    IReadOnlyList<Guid> RecipientUserIds,
    NotificationType Type,
    string Title,
    string Body,
    NotificationData Data,
    NotificationChannels Channels);

/// <summary>Where a notification goes. Combine with |, e.g. InApp | Push.</summary>
[Flags]
public enum NotificationChannels
{
    InApp = 1,
    Push = 2,
    Email = 4,
}

/// <summary>
/// Ids a client needs to open what the notification is about. The server never sends a web route;
/// each app builds its own link from the type and these ids. ParticipantId is the sender of a chat-message.
/// </summary>
public sealed record NotificationData(
    Guid? TripId = null,
    string? TripNumber = null,
    Guid? OrderId = null,
    string? OrderNumber = null,
    Guid? ThreadId = null,
    Guid? ParticipantId = null);

// Sent as kebab-case strings by the host's JSON settings ("trip-assigned").

/// <summary>What a notification is about. The raising module per type: notifications-module-plan.md §3 (DI-34).</summary>
public enum NotificationType
{
    TripAssigned,
    TripUpdated,
    TripStarted,
    TripCancelled,
    ChatMessage,
    VehicleIssue,
    NewOrder,
    Quotation,
    Payment,
    PaymentReceived,
    PaymentOverdue,
    AccountApplication,
    ProfileChange,
    Security,
    LicenceExpiring,
    DocumentUploaded,
    ServiceOverdue,
    Mail,
    Utilisation,
}
