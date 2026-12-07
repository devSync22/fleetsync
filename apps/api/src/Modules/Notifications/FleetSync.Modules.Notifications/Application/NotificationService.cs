using FleetSync.Modules.Notifications.Application.Devices;
using FleetSync.Modules.Notifications.Application.Inbox;
using FleetSync.Modules.Notifications.Application.Preferences;
using FleetSync.Modules.Notifications.Domain;
using FleetSync.Modules.Notifications.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FleetSync.Modules.Notifications.Application;

/// <summary>
/// The signed-in user's inbox, phones and Profile switches (notifications-module-plan.md §4). Every query filters by
/// the user id from the token, so another user's rows are never read, changed or confirmed to exist.
/// </summary>
internal sealed class NotificationService(NotificationsDbContext db, TimeProvider clock)
{
    private const int MaxPageSize = 100;

    public async Task<NotificationPage> ListAsync(
        Guid userId, bool unreadOnly, int page, int pageSize, CancellationToken cancellationToken)
    {
        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 1, MaxPageSize);

        var mine = db.Notifications.AsNoTracking().Where(n => n.RecipientUserId == userId);
        var unreadCount = await mine.CountAsync(n => n.ReadAt == null, cancellationToken);
        var listed = unreadOnly ? mine.Where(n => n.ReadAt == null) : mine;

        var items = await listed
            .OrderByDescending(n => n.CreatedAt)
            .ThenByDescending(n => n.Id) // same CreatedAt (one SendAsync): stable order across pages
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(n => new NotificationResponse(n.Id, n.Type, n.Title, n.Body, n.Data, n.CreatedAt, n.ReadAt))
            .ToListAsync(cancellationToken);

        var totalCount = unreadOnly ? unreadCount : await mine.CountAsync(cancellationToken);
        return new NotificationPage(items, page, pageSize, totalCount, unreadCount);
    }

    /// <summary>One UPDATE; only unread rows change, so a second call keeps the first read time.</summary>
    public async Task MarkReadAsync(Guid userId, MarkNotificationsReadRequest request, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var ids = request.Ids ?? [];

        await db.Notifications
            .Where(n => n.RecipientUserId == userId && n.ReadAt == null && (request.All || ids.Contains(n.Id)))
            .ExecuteUpdateAsync(set => set.SetProperty(n => n.ReadAt, now), cancellationToken);
    }

    /// <summary>Created = false when the token was already registered: it moves to this user and is active again.</summary>
    public async Task<(RegisterDeviceResponse Device, bool Created)> RegisterDeviceAsync(
        Guid userId, RegisterDeviceRequest request, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var device = await db.DevicePushTokens.SingleOrDefaultAsync(d => d.Token == request.PushToken, cancellationToken);
        var created = device is null;

        if (device is null)
        {
            device = new DevicePushToken(userId, request.PushToken, request.Platform, now);
            db.DevicePushTokens.Add(device);
        }
        else
        {
            device.RegisterAgain(userId, request.Platform, now);
        }

        await db.SaveChangesAsync(cancellationToken);
        return (new RegisterDeviceResponse(device.Id), created);
    }

    /// <summary>Sign-out: the row is deleted (a token is not a business record). False = not found or not this user's.</summary>
    public async Task<bool> RemoveDeviceAsync(Guid userId, Guid deviceId, CancellationToken cancellationToken) =>
        await db.DevicePushTokens
            .Where(d => d.Id == deviceId && d.UserId == userId)
            .ExecuteDeleteAsync(cancellationToken) > 0;

    /// <summary>No row means both switches are on.</summary>
    public async Task<NotificationPreferences> GetPreferencesAsync(Guid userId, CancellationToken cancellationToken) =>
        await db.NotificationPreferences.AsNoTracking()
            .Where(p => p.UserId == userId)
            .Select(p => new NotificationPreferences(p.TripUpdates, p.ChatMessages))
            .SingleOrDefaultAsync(cancellationToken)
        ?? new NotificationPreferences(TripUpdates: true, ChatMessages: true);

    public async Task<NotificationPreferences> UpdatePreferencesAsync(
        Guid userId, NotificationPreferences request, CancellationToken cancellationToken)
    {
        var preference = await db.NotificationPreferences.SingleOrDefaultAsync(p => p.UserId == userId, cancellationToken);
        if (preference is null)
        {
            preference = new NotificationPreference(userId);
            db.NotificationPreferences.Add(preference);
        }

        preference.Update(request.TripUpdates, request.ChatMessages);
        await db.SaveChangesAsync(cancellationToken);
        return new NotificationPreferences(preference.TripUpdates, preference.ChatMessages);
    }
}
