namespace FleetSync.Modules.Payments.Contracts;

/// <summary>
/// Something that happened to a card payment, published in-process after the change is committed
/// (payments-module-plan.md §6.2). A module reacts by registering an <see cref="IPaymentEventHandler{TEvent}"/>.
/// A handler that fails is logged and never undoes the payment.
/// </summary>
public interface IPaymentEvent
{
    Guid PaymentId { get; }

    string PaymentNumber { get; }

    Guid OrderId { get; }

    string OrderNumber { get; }

    DateTimeOffset OccurredAt { get; }
}

/// <summary>Reacts to one kind of payment event. Register it as a scoped service in the reacting module.</summary>
public interface IPaymentEventHandler<in TEvent>
    where TEvent : IPaymentEvent
{
    Task HandleAsync(TEvent paymentEvent, CancellationToken cancellationToken);
}

/// <summary>
/// PayHere reported the payment successful. <see cref="OrderRecorded"/> is false in the rare case the order could no
/// longer take it (already paid by another attempt, or cancelled meanwhile): the money was taken and needs a refund.
/// </summary>
public sealed record PaymentSucceeded(
    Guid PaymentId,
    string PaymentNumber,
    Guid OrderId,
    string OrderNumber,
    Guid CustomerCompanyId,
    Guid CustomerUserId,
    decimal Amount,
    string Currency,
    bool OrderRecorded,
    DateTimeOffset OccurredAt) : IPaymentEvent;

/// <summary>PayHere reported the payment failed (declined, insufficient funds…). <see cref="Reason"/> is PayHere's message.</summary>
public sealed record PaymentFailed(
    Guid PaymentId,
    string PaymentNumber,
    Guid OrderId,
    string OrderNumber,
    Guid CustomerCompanyId,
    Guid CustomerUserId,
    decimal Amount,
    string Currency,
    string? Reason,
    DateTimeOffset OccurredAt) : IPaymentEvent;
