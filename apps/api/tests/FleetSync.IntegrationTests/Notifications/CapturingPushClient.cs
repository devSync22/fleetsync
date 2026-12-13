using System.Collections.Concurrent;
using FleetSync.Modules.Notifications.Infrastructure.Push;

namespace FleetSync.IntegrationTests.Notifications;

/// <summary>Stands in for Expo: keeps every push and answers DeviceNotRegistered for the tokens a test marks.</summary>
internal sealed class CapturingPushClient : IExpoPushClient
{
    private readonly ConcurrentQueue<ExpoPushMessage> _sent = new();
    private readonly ConcurrentDictionary<string, bool> _notRegistered = new();

    public IReadOnlyList<ExpoPushMessage> SentTo(string token) => _sent.Where(m => m.To == token).ToList();

    /// <summary>Expo will answer DeviceNotRegistered for this token.</summary>
    public void MarkNotRegistered(string token) => _notRegistered[token] = true;

    public Task<ExpoSendResult> SendAsync(IReadOnlyList<ExpoPushMessage> messages, CancellationToken cancellationToken)
    {
        foreach (var message in messages)
        {
            _sent.Enqueue(message);
        }

        // No tickets: receipts are covered by the unit tests (PushReceiptCheckerTests).
        return Task.FromResult(new ExpoSendResult(messages.Select(m => m.To).Where(_notRegistered.ContainsKey).ToList(), []));
    }

    public Task<IReadOnlyList<string>> GetNotRegisteredReceiptsAsync(IReadOnlyList<string> ticketIds, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<string>>([]);
}
