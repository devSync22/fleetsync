namespace FleetSync.Modules.Notifications.Domain;

/// <summary>
/// A phone's Expo push token, registered after sign-in. The token is a device secret:
/// never logged and never put in a URL (the phone deletes its registration by <see cref="Id"/>).
/// </summary>
internal sealed class DevicePushToken
{
    // Required by EF Core.
    private DevicePushToken()
    {
    }

    public DevicePushToken(Guid userId, string token, DevicePlatform platform, DateTimeOffset now)
    {
        Id = Guid.CreateVersion7();
        UserId = userId;
        Token = token;
        Platform = platform;
        CreatedAt = now;
        LastSeenAt = now;
    }

    public Guid Id { get; private set; }

    public Guid UserId { get; private set; }

    /// <summary>Unique: one phone belongs to one user at a time.</summary>
    public string Token { get; private set; } = string.Empty;

    public DevicePlatform Platform { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset LastSeenAt { get; private set; }

    /// <summary>False once Expo reports the token as no longer registered: no pushes go to it until the phone registers again.</summary>
    public bool IsActive { get; private set; } = true;

    /// <summary>The same phone registered again, possibly by another user who signed in on it: it now belongs to them.</summary>
    public void RegisterAgain(Guid userId, DevicePlatform platform, DateTimeOffset now)
    {
        UserId = userId;
        Platform = platform;
        LastSeenAt = now;
        IsActive = true;
    }

    public void Deactivate() => IsActive = false;
}
