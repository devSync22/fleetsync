using System.Threading.Channels;
using FleetSync.Modules.Notifications.Contracts;
using FleetSync.Modules.Notifications.Domain;
using Microsoft.Extensions.Logging;

namespace FleetSync.Modules.Notifications.Infrastructure.Push;

/// <summary>One saved notification waiting to be pushed to its recipient's phones.</summary>
internal sealed record PushMessage(Guid NotificationId, Guid UserId, NotificationType Type, string Title, string Body, NotificationData Data)
{
    public static PushMessage From(Notification n) => new(n.Id, n.RecipientUserId, n.Type, n.Title, n.Body, n.Data);
}

/// <summary>
/// Hands saved notifications to <see cref="PushDeliveryService"/> without making the request wait for Expo.
/// shortcut: in-memory, so pushes still queued when the app stops or crashes are lost (the in-app notification is
/// already saved); move to an outbox table written in the same transaction if missed pushes become a problem.
/// </summary>
internal sealed partial class PushQueue(ILogger<PushQueue> logger)
{
    /// <summary>Bounded so a stuck worker can't grow memory without limit.</summary>
    public const int Capacity = 1000;

    // FullMode Wait + TryWrite: TryWrite returns false when full instead of waiting (DropWrite would drop silently).
    private readonly Channel<PushMessage> _channel = Channel.CreateBounded<PushMessage>(
        new BoundedChannelOptions(Capacity) { FullMode = BoundedChannelFullMode.Wait, SingleReader = true });

    public ChannelReader<PushMessage> Reader => _channel.Reader;

    /// <summary>Never blocks and never throws: a full queue drops the push with a warning.</summary>
    public void Enqueue(PushMessage message)
    {
        if (!_channel.Writer.TryWrite(message))
        {
            LogQueueFull(message.Type, Capacity);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Push queue full ({Capacity}): {Type} push dropped; the in-app notification is saved.")]
    private partial void LogQueueFull(NotificationType type, int capacity);
}
