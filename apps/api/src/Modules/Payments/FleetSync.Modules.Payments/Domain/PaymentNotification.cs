namespace FleetSync.Modules.Payments.Domain;

/// <summary>
/// One PayHere notify call, kept for audit and idempotency (payments-module-plan.md §3). Values are stored as PayHere
/// sent them. <b>Never stored:</b> <c>md5sig</c>, card holder name, card number or expiry, the raw body.
/// </summary>
internal sealed class PaymentNotification
{
    private PaymentNotification()
    {
    }

    public Guid Id { get; private set; }

    /// <summary>The attempt it was for; null when <see cref="PayHereOrderId"/> matched none.</summary>
    public Guid? PaymentId { get; private set; }

    public DateTimeOffset ReceivedAt { get; private set; }

    /// <summary>PayHere's <c>order_id</c> as sent (our payment number).</summary>
    public string? PayHereOrderId { get; private set; }

    public string? PayHerePaymentId { get; private set; }

    /// <summary><c>status_code</c> as sent.</summary>
    public string? StatusCode { get; private set; }

    /// <summary><c>payhere_amount</c> as sent (text, so a mismatch is kept exactly).</summary>
    public string? Amount { get; private set; }

    public string? Currency { get; private set; }

    public bool SignatureValid { get; private set; }

    public NotificationOutcome Outcome { get; private set; }

    /// <summary>Short and fixed ("Amount or currency doesn't match the attempt."); never contains form values.</summary>
    public string? Reason { get; private set; }

    public static PaymentNotification Record(
        Guid? paymentId,
        string? payHereOrderId,
        string? payHerePaymentId,
        string? statusCode,
        string? amount,
        string? currency,
        bool signatureValid,
        NotificationOutcome outcome,
        string? reason,
        DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(now),
        PaymentId = paymentId,
        ReceivedAt = now,
        // Anyone can post to the notify URL: keep what they send from overflowing the columns.
        PayHereOrderId = Truncate(payHereOrderId, PaymentFieldLengths.NotifiedId),
        PayHerePaymentId = Truncate(payHerePaymentId, PaymentFieldLengths.NotifiedId),
        StatusCode = Truncate(statusCode, PaymentFieldLengths.NotifiedCode),
        Amount = Truncate(amount, PaymentFieldLengths.NotifiedAmount),
        Currency = Truncate(currency, PaymentFieldLengths.NotifiedCode),
        SignatureValid = signatureValid,
        Outcome = outcome,
        Reason = Truncate(reason, PaymentFieldLengths.Reason),
    };

    private static string? Truncate(string? value, int max) => PaymentFieldLengths.Truncate(value, max);
}
