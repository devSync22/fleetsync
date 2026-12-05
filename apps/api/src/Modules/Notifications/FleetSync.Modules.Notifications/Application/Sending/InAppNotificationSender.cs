using FleetSync.Modules.Notifications.Contracts;
using FleetSync.Modules.Notifications.Domain;
using FleetSync.Modules.Notifications.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace FleetSync.Modules.Notifications.Application.Sending;

/// <summary>
/// Stores one in-app notification per recipient whose Profile switches allow the type (team decision on KAN-349).
/// Never throws for delivery problems: the caller's trip, order or message is already saved (plan §6).
/// </summary>
internal sealed partial class InAppNotificationSender(
    NotificationsDbContext db,
    TimeProvider clock,
    ILogger<InAppNotificationSender> logger) : INotificationSender
{
    public async Task SendAsync(NotificationRequest request, CancellationToken cancellationToken = default)
    {
        // Programming errors in the calling module, not delivery problems: fail loudly.
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Title);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Body);

        var recipients = request.RecipientUserIds.Distinct().ToList();

        if (request.Channels.HasFlag(NotificationChannels.Email))
        {
            // Email belongs to Email Management (KAN-92); no address is logged.
            LogEmailNotHandled(request.Type);
        }

        if (!request.Channels.HasFlag(NotificationChannels.InApp) || recipients.Count == 0)
        {
            return;
        }

        try
        {
            // One query for every recipient's switches; no row means everything is on.
            var preferences = await db.NotificationPreferences
                .Where(p => recipients.Contains(p.UserId))
                .ToDictionaryAsync(p => p.UserId, cancellationToken);

            var now = clock.GetUtcNow();
            foreach (var userId in recipients)
            {
                if (preferences.TryGetValue(userId, out var preference) && !preference.Allows(request.Type))
                {
                    continue;
                }

                db.Notifications.Add(new Notification(userId, request.Type, request.Title, request.Body, request.Data, now));
            }

            await db.SaveChangesAsync(cancellationToken);
            // shortcut: no push yet (Channels.Push is ignored); add the Expo push client here when the dev build exists.
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogSendFailed(exception, request.Type, recipients.Count);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Email channel for {Type} not sent: email belongs to Email Management (KAN-92).")]
    private partial void LogEmailNotHandled(NotificationType type);

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not store {Type} notification for {RecipientCount} recipient(s).")]
    private partial void LogSendFailed(Exception exception, NotificationType type, int recipientCount);
}
