namespace FleetSync.Modules.Notifications.Application.Preferences;

/// <summary>
/// GET and PUT /api/notifications/preferences (the Profile switches). They decide whether the user gets the type at
/// all, in-app and push (KAN-349 option B): <see cref="TripUpdates"/> covers trip-* types, <see cref="ChatMessages"/> covers chat-message.
/// </summary>
internal sealed record NotificationPreferences(bool TripUpdates, bool ChatMessages);
