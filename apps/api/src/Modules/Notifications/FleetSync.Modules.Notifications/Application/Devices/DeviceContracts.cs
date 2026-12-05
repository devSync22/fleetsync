using FleetSync.Modules.Notifications.Domain;

namespace FleetSync.Modules.Notifications.Application.Devices;

/// <summary>
/// Body of POST /api/notifications/devices: the phone's Expo push token. The token is never logged or put in a URL;
/// the phone removes its registration with DELETE /api/notifications/devices/{id}.
/// </summary>
internal sealed record RegisterDeviceRequest(string PushToken, DevicePlatform Platform);

internal sealed record RegisterDeviceResponse(Guid Id);
