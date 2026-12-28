using FleetSync.Modules.Payments.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace FleetSync.Modules.Payments.Application;

/// <summary>
/// Calls every registered <see cref="IPaymentEventHandler{TEvent}"/> after the payment is committed. A failing handler
/// is logged and doesn't stop the others or undo the payment.
/// </summary>
internal sealed partial class PaymentEventPublisher(IServiceProvider services, ILogger<PaymentEventPublisher> logger)
{
    public async Task PublishAsync<TEvent>(TEvent paymentEvent, CancellationToken cancellationToken)
        where TEvent : IPaymentEvent
    {
        foreach (var handler in services.GetServices<IPaymentEventHandler<TEvent>>())
        {
            try
            {
                await handler.HandleAsync(paymentEvent, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                LogHandlerFailed(exception, typeof(TEvent).Name, handler.GetType().Name, paymentEvent.PaymentNumber);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "{EventName} handler {Handler} failed for {PaymentNumber}.")]
    private partial void LogHandlerFailed(Exception exception, string eventName, string handler, string paymentNumber);
}
