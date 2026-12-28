using FleetSync.Modules.Orders.Contracts;
using FleetSync.Modules.Payments.Application.Common;
using FleetSync.Modules.Payments.Domain;
using FleetSync.Modules.Payments.Infrastructure.PayHere;
using FleetSync.Modules.Payments.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace FleetSync.Modules.Payments.Application.Checkout;

/// <summary>The checkout result: the attempt's payload, and whether it was created now (201) or reused (200).</summary>
internal sealed record CheckoutResult(CheckoutResponse Response, bool Created);

/// <summary>
/// Use case "Make Online Payment", step 1 (plan §2 and §4.1): checks the order is payable, keeps at most one open
/// attempt per order (§5.3) and signs the PayHere payload on the server. The amount always comes from Orders.
/// </summary>
internal sealed partial class CheckoutService(
    PaymentsDbContext db,
    IOrdersForPayments orders,
    IPaymentNumbers numbers,
    IOptions<PayHereOptions> payHereOptions,
    IOptions<PaymentsOptions> paymentsOptions,
    TimeProvider clock,
    ILogger<CheckoutService> logger)
{
    public async Task<Result<CheckoutResult>> StartAsync(
        PayingCustomer customer, string orderNumber, CancellationToken cancellationToken)
    {
        var payHere = payHereOptions.Value;
        if (!payHere.IsConfigured)
        {
            return PaymentErrors.GatewayUnavailable();
        }

        var order = await orders.GetPayableAsync(orderNumber, customer.CompanyId, cancellationToken);
        if (order is null)
        {
            return PaymentErrors.OrderNotFound(orderNumber.Trim().ToUpperInvariant());
        }

        var now = clock.GetUtcNow();
        if (CheckoutRules.Check(order, now) is { } refusal)
        {
            return refusal;
        }

        var timeout = TimeSpan.FromMinutes(paymentsOptions.Value.PendingTimeoutMinutes);
        var open = await OpenAttemptAsync(order.OrderId, cancellationToken);
        if (open is not null)
        {
            if (CheckoutRules.IsReusable(open, now, timeout))
            {
                return Reply(open, customer, order, payHere, created: false);
            }

            // Too old to reuse: PayHere order_ids aren't reused for a new payment, so this one expires first.
            open.Expire();
            await db.SaveChangesAsync(cancellationToken);
            LogExpired(open.PaymentNumber, order.OrderNumber);
        }

        var attempt = Payment.Start(
            await numbers.NextAsync(cancellationToken),
            order.OrderId,
            order.OrderNumber,
            customer.CompanyId,
            customer.UserId,
            order.PickupCity,
            order.DestinationCity,
            order.Amount!.Value,
            order.Currency,
            order.QuotationValidUntil,
            now);
        db.Payments.Add(attempt);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Another checkout for the same order won the race (one open attempt per order): return that one.
            db.ChangeTracker.Clear();
            var winner = await OpenAttemptAsync(order.OrderId, cancellationToken)
                ?? throw new InvalidOperationException($"No open payment for {order.OrderNumber} after a unique conflict.", exception);
            return Reply(winner, customer, order, payHere, created: false);
        }

        LogStarted(attempt.PaymentNumber, order.OrderNumber);
        return Reply(attempt, customer, order, payHere, created: true);
    }

    private Task<Payment?> OpenAttemptAsync(Guid orderId, CancellationToken cancellationToken) =>
        db.Payments.SingleOrDefaultAsync(p => p.OrderId == orderId && p.Status == PaymentStatus.Pending, cancellationToken);

    private static CheckoutResult Reply(
        Payment attempt, PayingCustomer customer, PayableOrder order, PayHereOptions payHere, bool created) =>
        new(
            new CheckoutResponse(
                attempt.PaymentNumber,
                attempt.OrderNumber,
                attempt.Status,
                attempt.Amount,
                attempt.Currency,
                CheckoutRules.Payload(attempt, customer, order, payHere)),
            created);

    [LoggerMessage(Level = LogLevel.Information, Message = "Checkout started: {PaymentNumber} for {OrderNumber}.")]
    private partial void LogStarted(string paymentNumber, string orderNumber);

    [LoggerMessage(Level = LogLevel.Information, Message = "Pending payment {PaymentNumber} for {OrderNumber} expired; starting a new attempt.")]
    private partial void LogExpired(string paymentNumber, string orderNumber);
}
