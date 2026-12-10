using FleetSync.Modules.Notifications.Contracts;
using FleetSync.Modules.Notifications.Domain;
using FleetSync.Modules.Notifications.Infrastructure.Persistence;
using FleetSync.Modules.Notifications.Infrastructure.Push;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace FleetSync.Modules.Notifications.Application.Sending;

/// <summary>
/// Stores one in-app notification per recipient whose Profile switches allow the type (team decision on KAN-349),
/// then queues the saved ones for push when the request asks for it.
/// Never throws for delivery problems: the caller's trip, order or message is already saved (plan §6).
/// </summary>
internal sealed partial class InAppNotificationSender(
    NotificationsDbContext db,
    TimeProvider clock,
    PushQueue pushQueue,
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
            var saved = new List<Notification>();
            foreach (var userId in recipients)
            {
                if (preferences.TryGetValue(userId, out var preference) && !preference.Allows(request.Type))
                {
                    continue;
                }

                var notification = new Notification(userId, request.Type, request.Title, request.Body, request.Data, now);
                db.Notifications.Add(notification);
                saved.Add(notification);
            }

            await db.SaveChangesAsync(cancellationToken);

            // Only after the save: push goes with a stored notification (option B). The worker sends it; this never waits.
            if (request.Channels.HasFlag(NotificationChannels.Push))
            {
                saved.ForEach(n => pushQueue.Enqueue(PushMessage.From(n)));
            }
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
