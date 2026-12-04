namespace FleetSync.Modules.Notifications.Domain;

// Sent as kebab-case strings by the host's JSON settings ("trip-assigned", "android").

/// <summary>What a notification is about. The raising module per type: notifications-module-plan.md §3 (DI-34).</summary>
internal enum NotificationType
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

internal enum DevicePlatform
{
    Ios,
    Android,
}
