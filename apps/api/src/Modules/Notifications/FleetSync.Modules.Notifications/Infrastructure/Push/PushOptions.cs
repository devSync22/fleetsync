namespace FleetSync.Modules.Notifications.Infrastructure.Push;

/// <summary>Settings under "Push" (appsettings; the access token from user-secrets or the host's secret store only).</summary>
internal sealed class PushOptions
{
    public const string SectionName = "Push";

    /// <summary>
    /// False = the Expo client makes no HTTP calls (Development and tests). Off unless configured, so a missing
    /// setting never sends real pushes. The queue and worker still run, so a test double can observe them.
    /// </summary>
    public bool Enabled { get; set; }

    /// <summary>Optional: needed only when "enhanced push security" is turned on for the Expo project. A secret.</summary>
    public string? ExpoAccessToken { get; set; }
}
