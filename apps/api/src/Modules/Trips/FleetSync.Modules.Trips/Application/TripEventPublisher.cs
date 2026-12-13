using FleetSync.Modules.Trips.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace FleetSync.Modules.Trips.Application;

/// <summary>
/// Hands a trip event to every <see cref="ITripEventHandler{TEvent}"/> other modules registered. Call it only after
/// the change is committed. A failing handler is logged and skipped: a notification problem never undoes a trip
/// (trips-availability-plan.md §7).
/// </summary>
internal sealed partial class TripEventPublisher(IServiceProvider services, ILogger<TripEventPublisher> logger)
{
    public async Task PublishAsync<TEvent>(TEvent tripEvent, CancellationToken cancellationToken)
        where TEvent : ITripEvent
    {
        foreach (var handler in services.GetServices<ITripEventHandler<TEvent>>())
        {
            try
            {
                await handler.HandleAsync(tripEvent, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                LogHandlerFailed(exception, typeof(TEvent).Name, handler.GetType().Name, tripEvent.TripNumber);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "{EventName} handler {Handler} failed for {TripNumber}.")]
    private partial void LogHandlerFailed(Exception exception, string eventName, string handler, string tripNumber);
}
