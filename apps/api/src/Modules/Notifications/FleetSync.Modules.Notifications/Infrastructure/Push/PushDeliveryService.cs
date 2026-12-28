using FleetSync.Modules.Notifications.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace FleetSync.Modules.Notifications.Infrastructure.Push;

/// <summary>
/// Reads <see cref="PushQueue"/> and pushes each notification to every active phone of its recipient. Phones Expo
/// reports as no longer registered are deactivated; accepted pushes are handed to <see cref="PushReceiptChecker"/>. A failure is logged and the loop carries on: it never stops the app.
/// </summary>
internal sealed partial class PushDeliveryService(
    PushQueue queue,
    PushReceiptChecker receipts,
    IServiceScopeFactory scopes,
    ILogger<PushDeliveryService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (await queue.Reader.WaitToReadAsync(stoppingToken))
            {
                // Everything already waiting goes out together (Expo takes 100 per request; the client splits more).
                var batch = new List<PushMessage>();
                while (batch.Count < ExpoPushClient.MaxBatchSize && queue.Reader.TryRead(out var message))
                {
                    batch.Add(message);
                }

                try
                {
                    await DeliverAsync(batch, stoppingToken);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    LogDeliveryFailed(exception, batch.Count);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The app is stopping.
        }
    }

    private async Task DeliverAsync(List<PushMessage> batch, CancellationToken cancellationToken)
    {
        // The worker is a singleton; the DbContext is scoped, so each batch gets its own scope.
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
        var expo = scope.ServiceProvider.GetRequiredService<IExpoPushClient>();

        var userIds = batch.Select(m => m.UserId).Distinct().ToList();
        var devices = await db.DevicePushTokens.AsNoTracking()
            .Where(d => userIds.Contains(d.UserId) && d.IsActive)
            .Select(d => new { d.UserId, d.Token })
            .ToListAsync(cancellationToken);

        var messages = batch
            .Join(devices, m => m.UserId, d => d.UserId, (m, d) => ExpoPushMessage.For(m, d.Token))
            .ToList();
        if (messages.Count == 0)
        {
            return;
        }

        var result = await expo.SendAsync(messages, cancellationToken);
        receipts.Track(result.Tickets);
        if (result.NotRegistered.Count > 0)
        {
            LogDeactivated(await DeactivateAsync(db, result.NotRegistered, cancellationToken));
        }
    }

    /// <summary>Marks the phones with these tokens inactive (never deleted); returns how many were found.</summary>
    public static async Task<int> DeactivateAsync(NotificationsDbContext db, IReadOnlyList<string> tokens, CancellationToken cancellationToken)
    {
        var stale = await db.DevicePushTokens.Where(d => tokens.Contains(d.Token) && d.IsActive).ToListAsync(cancellationToken);
        stale.ForEach(d => d.Deactivate());
        await db.SaveChangesAsync(cancellationToken);
        return stale.Count;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not deliver {Count} push notification(s).")]
    private partial void LogDeliveryFailed(Exception exception, int count);

    [LoggerMessage(Level = LogLevel.Information, Message = "Deactivated {Count} device(s) Expo reports as no longer registered.")]
    private partial void LogDeactivated(int count);
}
