namespace FleetSync.Modules.Notifications.Application;

/// <summary>
/// An expected failure, returned instead of thrown; the endpoints turn it into Problem Details with "errorCode"
/// (notifications-module-plan.md §7). <see cref="FieldErrors"/> set = a 400 validation problem.
/// </summary>
internal sealed record NotificationError(
    string Code,
    int StatusCode,
    string Title,
    string Detail,
    IReadOnlyDictionary<string, string[]>? FieldErrors = null);

internal static class NotificationErrors
{
    /// <summary>Unknown id or another user's registration: the same 404, so nobody learns which ids exist.</summary>
    public static readonly NotificationError DeviceNotFound = new(
        "notifications.device_not_found", 404, "Device not found", "This device registration doesn't exist or isn't yours.");

    public static NotificationError Validation(string field, string message) => new(
        "validation_failed", 400, "Some fields need attention", message, new Dictionary<string, string[]> { [field] = [message] });
}
