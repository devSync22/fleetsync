namespace FleetSync.Modules.Notifications.Domain;

// Sent as kebab-case strings by the host's JSON settings ("android").
// NotificationType is public in FleetSync.Modules.Notifications.Contracts, because other modules send it.

internal enum DevicePlatform
{
    Ios,
    Android,
}
