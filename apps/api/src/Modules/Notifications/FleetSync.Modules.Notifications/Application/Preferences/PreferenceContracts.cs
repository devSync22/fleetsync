namespace FleetSync.Modules.Notifications.Application.Preferences;

/// <summary>
/// GET and PUT /api/notifications/preferences (the Profile switches). They decide push only:
/// <see cref="TripUpdates"/> covers trip-* types, <see cref="ChatMessages"/> covers chat-message.
/// </summary>
internal sealed record NotificationPreferences(bool TripUpdates, bool ChatMessages);
