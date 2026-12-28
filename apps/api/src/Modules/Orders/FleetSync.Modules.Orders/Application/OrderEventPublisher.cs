using FleetSync.Modules.Orders.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace FleetSync.Modules.Orders.Application;

/// <summary>
/// Hands an order event to every <see cref="IOrderEventHandler{TEvent}"/> other modules registered. Called only after
/// the change is committed (<see cref="Infrastructure.Persistence.OrderStatusInterceptor"/>). A failing handler is
/// logged and skipped: a reaction elsewhere never undoes an order.
/// </summary>
internal sealed partial class OrderEventPublisher(IServiceProvider services, ILogger<OrderEventPublisher> logger)
{
    public async Task PublishAsync<TEvent>(TEvent orderEvent, CancellationToken cancellationToken)
        where TEvent : IOrderEvent
    {
        foreach (var handler in services.GetServices<IOrderEventHandler<TEvent>>())
        {
            try
            {
                await handler.HandleAsync(orderEvent, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                LogHandlerFailed(exception, typeof(TEvent).Name, handler.GetType().Name, orderEvent.OrderNumber);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "{EventName} handler {Handler} failed for {OrderNumber}.")]
    private partial void LogHandlerFailed(Exception exception, string eventName, string handler, string orderNumber);
}
