using FleetSync.Modules.Orders.Contracts;
using FleetSync.Modules.Payments.Contracts;
using FleetSync.Modules.Payments.Domain;
using FleetSync.Modules.Payments.Infrastructure.PayHere;
using FleetSync.Modules.Payments.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace FleetSync.Modules.Payments.Application.Notify;

/// <summary>
/// Applies a PayHere notify (plan §5.2, decided for KAN-269: once the form is parsed the answer is always 200; a
/// rejected call is recorded and logged and changes nothing). Every call is kept in <c>PaymentNotifications</c>.
/// A success or failure is saved together with the order's change, in one transaction (<see cref="PaymentTransactions"/>);
/// the event is published after the commit. Logs carry the payment number, PayHere payment id, status code and
/// outcome only: never the secret, md5sig, card details or the customer's contact.
/// </summary>
internal sealed partial class NotifyService(
    PaymentsDbContext db,
    PaymentTransactions transactions,
    IOrdersForPayments orders,
    PaymentEventPublisher events,
    IOptions<PayHereOptions> payHereOptions,
    TimeProvider clock,
    ILogger<NotifyService> logger)
{
    /// <summary>How many times a notify is tried when another change to the attempt or order wins a race.</summary>
    private const int Attempts = 2;

    public async Task<NotificationOutcome> HandleAsync(NotifyForm form, CancellationToken cancellationToken)
    {
        var payHere = payHereOptions.Value;
        if (NotifyRules.CheckSignature(form, payHere) is { } refusal)
        {
            return await RejectAsync(form, null, signatureValid: false, refusal, cancellationToken);
        }

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await ApplyAsync(form, cancellationToken);
            }
            catch (DbUpdateConcurrencyException) when (attempt < Attempts)
            {
                // Another notify changed the attempt first: reload and decide again (a duplicate is then recognised).
                db.ChangeTracker.Clear();
            }
        }
    }

    private async Task<NotificationOutcome> ApplyAsync(NotifyForm form, CancellationToken cancellationToken)
    {
        var payment = await db.Payments.SingleOrDefaultAsync(p => p.PaymentNumber == form.OrderId, cancellationToken);
        if (payment is null)
        {
            return await RejectAsync(form, null, signatureValid: true, NotifyRules.UnknownPayment, cancellationToken);
        }

        if (NotifyRules.CheckAmount(form, payment) is { } mismatch)
        {
            return await RejectAsync(form, payment, signatureValid: true, mismatch, cancellationToken);
        }

        if (NotifyRules.Status(form) is not var (code, status))
        {
            return await RejectAsync(form, payment, signatureValid: true, NotifyRules.UnknownStatus, cancellationToken);
        }

        if (form.PaymentId is { } payHereId
            && await db.Payments.AnyAsync(p => p.PayHerePaymentId == payHereId && p.Id != payment.Id, cancellationToken))
        {
            return await RejectAsync(form, payment, signatureValid: true, NotifyRules.PaymentIdInUse, cancellationToken);
        }

        switch (PaymentRules.Decide(payment.Status, status))
        {
            case TransitionDecision.Duplicate:
                await RecordAsync(form, payment, NotificationOutcome.Duplicate, null, cancellationToken);
                LogOutcome(payment.PaymentNumber, form.PaymentId, form.StatusCode, NotificationOutcome.Duplicate);
                return NotificationOutcome.Duplicate;

            case TransitionDecision.Ignore:
                await RecordAsync(form, payment, NotificationOutcome.Ignored, $"Already {payment.Status}.", cancellationToken);
                LogOutcome(payment.PaymentNumber, form.PaymentId, form.StatusCode, NotificationOutcome.Ignored);
                return NotificationOutcome.Ignored;
        }

        var now = clock.GetUtcNow();
        var cardLast4 = PaymentRules.CardLast4(form.CardNo);

        if (status is PaymentStatus.Succeeded or PaymentStatus.Failed)
        {
            await ApplyWithOrderAsync(form, payment, code, status, cardLast4, now, cancellationToken);
        }
        else
        {
            // Cancelled, pending or charged back: the order doesn't change (plan §3, "How the statuses map").
            payment.ApplyResult(status, code, form.PaymentId, form.StatusMessage, form.Method, cardLast4, now);
            db.Notifications.Add(Notification(form, payment, NotificationOutcome.Applied, null, now));
            await db.SaveChangesAsync(cancellationToken);
            if (status == PaymentStatus.ChargedBack)
            {
                LogChargedBack(payment.PaymentNumber, payment.OrderNumber);
            }
        }

        LogOutcome(payment.PaymentNumber, form.PaymentId, form.StatusCode, NotificationOutcome.Applied);
        await PublishAsync(payment, cancellationToken);
        return NotificationOutcome.Applied;
    }

    /// <summary>
    /// The attempt and the order in one transaction. If the order can't take the result any more (paid by another
    /// attempt, cancelled), the attempt is still saved, with <c>OrderRecorded = false</c>, because PayHere took the money.
    /// </summary>
    private async Task ApplyWithOrderAsync(
        NotifyForm form, Payment payment, int code, PaymentStatus status, string? cardLast4, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var succeeded = status == PaymentStatus.Succeeded;
        var result = await transactions.RunAsync(
            async transaction =>
            {
                payment.ApplyResult(status, code, form.PaymentId, form.StatusMessage, form.Method, cardLast4, now);
                await db.SaveChangesAsync(cancellationToken);

                var recorded = await orders.RecordPaymentAsync(
                    payment.OrderId, succeeded, payment.PayHerePaymentId, now, transaction, cancellationToken);
                if (recorded.Succeeded)
                {
                    payment.MarkOrderRecorded();
                    db.Notifications.Add(Notification(form, payment, NotificationOutcome.Applied, null, now));
                    await db.SaveChangesAsync(cancellationToken);
                }

                return recorded;
            },
            recorded => recorded.Succeeded,
            cancellationToken);

        if (result.Succeeded)
        {
            return;
        }

        if (result.ErrorCode == OrderErrorCodes.ConcurrentChange)
        {
            // Retried by HandleAsync, like a race on the attempt itself.
            throw new DbUpdateConcurrencyException($"The order for {payment.PaymentNumber} changed at the same time.");
        }

        // Rolled back (tracker cleared): save the attempt on its own, from a fresh copy.
        var fresh = await db.Payments.SingleAsync(p => p.Id == payment.Id, cancellationToken);
        if (PaymentRules.Decide(fresh.Status, status) == TransitionDecision.Apply)
        {
            fresh.ApplyResult(status, code, form.PaymentId, form.StatusMessage, form.Method, cardLast4, now);
        }

        db.Notifications.Add(Notification(
            form, fresh, NotificationOutcome.Applied, $"Order not recorded ({result.ErrorCode}).", now));
        await db.SaveChangesAsync(cancellationToken);

        if (succeeded)
        {
            LogPaidButOrderNotRecorded(fresh.PaymentNumber, fresh.OrderNumber, result.ErrorCode);
        }
        else
        {
            LogFailedOrderNotRecorded(fresh.PaymentNumber, fresh.OrderNumber, result.ErrorCode);
        }
    }

    private async Task PublishAsync(Payment payment, CancellationToken cancellationToken)
    {
        // Read back what was committed (the fallback path saves a fresh copy).
        var saved = await db.Payments.AsNoTracking().SingleAsync(p => p.Id == payment.Id, cancellationToken);
        switch (saved.Status)
        {
            case PaymentStatus.Succeeded:
                await events.PublishAsync(
                    new PaymentSucceeded(
                        saved.Id, saved.PaymentNumber, saved.OrderId, saved.OrderNumber, saved.CustomerCompanyId,
                        saved.CustomerUserId, saved.Amount, saved.Currency, saved.OrderRecorded,
                        saved.CompletedAt ?? clock.GetUtcNow()),
                    cancellationToken);
                break;

            case PaymentStatus.Failed:
                await events.PublishAsync(
                    new PaymentFailed(
                        saved.Id, saved.PaymentNumber, saved.OrderId, saved.OrderNumber, saved.CustomerCompanyId,
                        saved.CustomerUserId, saved.Amount, saved.Currency, saved.StatusMessage,
                        saved.CompletedAt ?? clock.GetUtcNow()),
                    cancellationToken);
                break;
        }
    }

    private async Task<NotificationOutcome> RejectAsync(
        NotifyForm form, Payment? payment, bool signatureValid, string reason, CancellationToken cancellationToken)
    {
        db.ChangeTracker.Clear();
        db.Notifications.Add(PaymentNotification.Record(
            payment?.Id, form.OrderId, form.PaymentId, form.StatusCode, form.Amount, form.Currency,
            signatureValid, NotificationOutcome.Rejected, reason, clock.GetUtcNow()));
        await db.SaveChangesAsync(cancellationToken);

        LogRejected(form.OrderId, form.PaymentId, form.StatusCode, reason);
        return NotificationOutcome.Rejected;
    }

    private async Task RecordAsync(
        NotifyForm form, Payment payment, NotificationOutcome outcome, string? reason, CancellationToken cancellationToken)
    {
        db.Notifications.Add(Notification(form, payment, outcome, reason, clock.GetUtcNow()));
        await db.SaveChangesAsync(cancellationToken);
    }

    private static PaymentNotification Notification(
        NotifyForm form, Payment payment, NotificationOutcome outcome, string? reason, DateTimeOffset now) =>
        PaymentNotification.Record(
            payment.Id, form.OrderId, form.PaymentId, form.StatusCode, form.Amount, form.Currency,
            signatureValid: true, outcome, reason, now);

    [LoggerMessage(Level = LogLevel.Information, Message = "PayHere notify for {PaymentNumber} (PayHere {PayHerePaymentId}, status {StatusCode}): {Outcome}.")]
    private partial void LogOutcome(string paymentNumber, string? payHerePaymentId, string statusCode, NotificationOutcome outcome);

    [LoggerMessage(Level = LogLevel.Warning, Message = "PayHere notify rejected for order_id {OrderId} (PayHere {PayHerePaymentId}, status {StatusCode}): {Reason}")]
    private partial void LogRejected(string orderId, string? payHerePaymentId, string statusCode, string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Payment {PaymentNumber} succeeded but order {OrderNumber} could not be marked paid ({ErrorCode}). Follow up for a refund.")]
    private partial void LogPaidButOrderNotRecorded(string paymentNumber, string orderNumber, string? errorCode);

    [LoggerMessage(Level = LogLevel.Information, Message = "Payment {PaymentNumber} failed; order {OrderNumber} no longer waits for a payment ({ErrorCode}), so it is unchanged.")]
    private partial void LogFailedOrderNotRecorded(string paymentNumber, string orderNumber, string? errorCode);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Payment {PaymentNumber} for {OrderNumber} was charged back by the card holder's bank.")]
    private partial void LogChargedBack(string paymentNumber, string orderNumber);
}
