using FleetSync.Modules.Notifications.Domain;

namespace FleetSync.Modules.Notifications.Application.Inbox;

/// <summary>
/// Ids a client needs to open what the notification is about. The server never sends a web route;
/// each app builds its own link from <see cref="NotificationResponse.Type"/> and these ids.
/// </summary>
internal sealed record NotificationData(
    Guid? TripId,
    string? TripNumber,
    Guid? OrderId,
    string? OrderNumber,
    Guid? ThreadId,
    Guid? ParticipantId);

/// <summary>One in-app notification for the signed-in user.</summary>
internal sealed record NotificationResponse(
    Guid Id,
    NotificationType Type,
    string Title,
    string Body,
    NotificationData Data,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ReadAt);

/// <summary>GET /api/notifications — newest first; <see cref="UnreadCount"/> feeds the bell badge.</summary>
internal sealed record NotificationPage(
    IReadOnlyList<NotificationResponse> Items,
    int Page,
    int PageSize,
    int TotalCount,
    int UnreadCount);

/// <summary>Body of POST /api/notifications/read (1–100 ids). Ids that aren't the user's are ignored.</summary>
internal sealed record MarkNotificationsReadRequest(IReadOnlyList<Guid> Ids);
