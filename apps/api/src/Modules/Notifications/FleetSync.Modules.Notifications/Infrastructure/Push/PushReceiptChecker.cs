using System.Collections.Concurrent;
using FleetSync.Modules.Notifications.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace FleetSync.Modules.Notifications.Infrastructure.Push;

/// <summary>
/// Expo only knows whether a push reached the phone some minutes after accepting it. This keeps each accepted ticket,
/// asks Expo for its receipt <see cref="ReceiptDelay"/> later, and deactivates phones whose receipt is DeviceNotRegistered.
/// shortcut: tickets are kept in memory, so the checks still waiting are lost when the app restarts (the phone is then
/// caught by the next push's ticket or receipt instead); move them to a table if the API runs on more than one instance.
/// </summary>
internal sealed partial class PushReceiptChecker(
    IServiceScopeFactory scopes,
    TimeProvider clock,
    ILogger<PushReceiptChecker> logger) : BackgroundService
{
    /// <summary>Expo's advice: receipts are usually ready within 15 minutes.</summary>
    public static readonly TimeSpan ReceiptDelay = TimeSpan.FromMinutes(15);

    /// <summary>Bounds memory if Expo is unreachable for a long time; tickets past this are dropped with a warning.</summary>
    public const int Capacity = 10_000;

    private static readonly TimeSpan CheckInterval = TimeSpan.FromMinutes(1);

    private readonly ConcurrentQueue<(PushTicket Ticket, DateTimeOffset DueAt)> _pending = new();

    public int PendingCount => _pending.Count;

    /// <summary>Called by <see cref="PushDeliveryService"/> after each send. Never throws.</summary>
    public void Track(IReadOnlyList<PushTicket> tickets)
    {
        var dueAt = clock.GetUtcNow() + ReceiptDelay;
        foreach (var ticket in tickets)
        {
            if (_pending.Count >= Capacity)
            {
                LogFull(Capacity);
                return;
            }

            _pending.Enqueue((ticket, dueAt));
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(CheckInterval, clock);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    await CheckDueAsync(stoppingToken);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    LogCheckFailed(exception);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The app is stopping.
        }
    }

    /// <summary>Asks Expo for every ticket that is due and deactivates the phones it reports as not registered.</summary>
    public async Task CheckDueAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var tokens = await TakeNotRegisteredAsync(scope.ServiceProvider.GetRequiredService<IExpoPushClient>(), cancellationToken);
        if (tokens.Count > 0)
        {
            var db = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
            LogDeactivated(await PushDeliveryService.DeactivateAsync(db, tokens, cancellationToken));
        }
    }

    /// <summary>Removes the due tickets from the queue and returns the phones whose receipt is DeviceNotRegistered.</summary>
    public async Task<IReadOnlyList<string>> TakeNotRegisteredAsync(IExpoPushClient expo, CancellationToken cancellationToken)
    {
        // Tickets are queued in time order, so the due ones are at the front.
        var now = clock.GetUtcNow();
        var due = new List<PushTicket>();
        while (_pending.TryPeek(out var next) && next.DueAt <= now && _pending.TryDequeue(out next))
        {
            due.Add(next.Ticket);
        }

        if (due.Count == 0)
        {
            return [];
        }

        var notRegistered = (await expo.GetNotRegisteredReceiptsAsync(due.Select(t => t.Id).ToList(), cancellationToken)).ToHashSet();
        return due.Where(t => notRegistered.Contains(t.Id)).Select(t => t.Token).Distinct().ToList();
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Deactivated {Count} device(s) whose Expo receipt says no longer registered.")]
    private partial void LogDeactivated(int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Push receipt queue full ({Capacity}): receipts for newer pushes are not checked.")]
    private partial void LogFull(int capacity);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not check Expo push receipts.")]
    private partial void LogCheckFailed(Exception exception);
}
