using FleetSync.Modules.Notifications.Domain;

namespace FleetSync.Modules.Notifications.Application.Devices;

/// <summary>
/// Body of POST /api/notifications/devices: the phone's Expo push token. The token is never logged or put in a URL;
/// the phone removes its registration with DELETE /api/notifications/devices/{id}.
/// </summary>
internal sealed record RegisterDeviceRequest(string PushToken, DevicePlatform Platform)
{
    /// <summary>The column's length (NotificationsDbContext).</summary>
    public const int MaxTokenLength = 255;

    public NotificationError? Validate()
    {
        if (string.IsNullOrWhiteSpace(PushToken) || PushToken.Length > MaxTokenLength)
        {
            return NotificationErrors.Validation("pushToken", $"Send the Expo push token (at most {MaxTokenLength} characters).");
        }

        // The JSON converter also accepts numbers, so 7 would bind to an undefined platform.
        return Enum.IsDefined(Platform) ? null : NotificationErrors.Validation("platform", "Platform must be ios or android.");
    }
}

internal sealed record RegisterDeviceResponse(Guid Id);
