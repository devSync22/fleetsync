using FleetSync.Modules.Payments.Contracts;

namespace FleetSync.Modules.Payments.Application.Invoices;

/// <summary>
/// Issues the invoice when a payment succeeds and the order recorded it (published after the notify commits). If this
/// fails, the publisher logs it and <see cref="InvoiceBackfill"/> issues the invoice at the next startup.
/// </summary>
internal sealed class InvoiceOnPaymentSucceeded(InvoiceIssuer issuer) : IPaymentEventHandler<PaymentSucceeded>
{
    public async Task HandleAsync(PaymentSucceeded paymentEvent, CancellationToken cancellationToken)
    {
        if (paymentEvent.OrderRecorded)
        {
            await issuer.IssueAsync(paymentEvent.PaymentId, cancellationToken);
        }
    }
}
