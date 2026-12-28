using System.Collections.Concurrent;
using System.Threading.Channels;

namespace FleetSync.Modules.Email.Infrastructure.Delivery;

internal sealed record RedactedEmailPayload(string? TextBody, string? HtmlBody);

/// <summary>
/// Bounded non-blocking wake-up signal for <see cref="EmailDispatchWorker"/> and transient in-memory store
/// for redacted email bodies (<c>IsBodyRedacted = true</c>) so single-use tokens are never persisted at rest.
/// </summary>
internal sealed class EmailDispatchSignal
{
    private readonly Channel<bool> _channel = Channel.CreateBounded<bool>(
        new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });

    private readonly ConcurrentDictionary<Guid, RedactedEmailPayload> _redactedPayloads = new();

    public void Notify() => _channel.Writer.TryWrite(true);

    public async ValueTask<bool> WaitToReadAsync(CancellationToken cancellationToken) =>
        await _channel.Reader.WaitToReadAsync(cancellationToken);

    public bool TryConsume() => _channel.Reader.TryRead(out _);

    public void StoreRedactedPayload(Guid emailLogId, string? textBody, string? htmlBody) =>
        _redactedPayloads[emailLogId] = new RedactedEmailPayload(textBody, htmlBody);

    public bool TryGetRedactedPayload(Guid emailLogId, out RedactedEmailPayload? payload) =>
        _redactedPayloads.TryGetValue(emailLogId, out payload);

    public void RemoveRedactedPayload(Guid emailLogId) =>
        _redactedPayloads.TryRemove(emailLogId, out _);
}
