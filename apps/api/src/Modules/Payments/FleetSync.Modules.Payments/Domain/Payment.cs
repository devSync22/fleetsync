namespace FleetSync.Modules.Payments.Domain;

/// <summary>
/// One payment attempt for an order (EER PAYMENT plus the PayHere fields of DI-22; payments-module-plan.md §3). A
/// failed, cancelled or expired attempt is kept (EER relationship 28). The payment number is also PayHere's
/// <c>order_id</c>, so a new attempt always gets a new number.
/// </summary>
internal sealed class Payment
{
    private Payment()
    {
    }

    public Guid Id { get; private set; }

    /// <summary>"PAY-2026-000123".</summary>
    public string PaymentNumber { get; private set; } = string.Empty;

    /// <summary>The Orders order (no foreign key across schemas, ADR-0002).</summary>
    public Guid OrderId { get; private set; }

    public string OrderNumber { get; private set; } = string.Empty;

    /// <summary>Every customer query filters by it.</summary>
    public Guid CustomerCompanyId { get; private set; }

    /// <summary>Who started the checkout.</summary>
    public Guid CustomerUserId { get; private set; }

    public string PickupCity { get; private set; } = string.Empty;

    public string DestinationCity { get; private set; } = string.Empty;

    /// <summary>The accepted quotation's total at checkout (LKR).</summary>
    public decimal Amount { get; private set; }

    public string Currency { get; private set; } = string.Empty;

    /// <summary>Until when the accepted quotation could be paid (DI-47), for the result page's "Try again".</summary>
    public DateTimeOffset? QuotationValidUntil { get; private set; }

    public PaymentStatus Status { get; private set; }

    /// <summary>PayHere's <c>payment_id</c>, from the notify; the customer's reference.</summary>
    public string? PayHerePaymentId { get; private set; }

    /// <summary>The last PayHere <c>status_code</c> applied.</summary>
    public int? StatusCode { get; private set; }

    /// <summary>PayHere's <c>status_message</c> (the failure reason the web shows).</summary>
    public string? StatusMessage { get; private set; }

    /// <summary>VISA, MASTER, AMEX…</summary>
    public string? Method { get; private set; }

    public string? CardLast4 { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>When the attempt first reached succeeded, failed or cancelled.</summary>
    public DateTimeOffset? CompletedAt { get; private set; }

    /// <summary>
    /// True once the order took the result (paid or payment-failed). A succeeded attempt with false needs a refund:
    /// the order was paid by another attempt or cancelled meanwhile (plan §5.4).
    /// </summary>
    public bool OrderRecorded { get; private set; }

    /// <summary>PostgreSQL xmin: two notify calls racing on one attempt can't both win.</summary>
    public uint Version { get; private set; }

    public static Payment Start(
        string paymentNumber,
        Guid orderId,
        string orderNumber,
        Guid customerCompanyId,
        Guid customerUserId,
        string pickupCity,
        string destinationCity,
        decimal amount,
        string currency,
        DateTimeOffset? quotationValidUntil,
        DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(paymentNumber);
        ArgumentException.ThrowIfNullOrWhiteSpace(orderNumber);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(amount);

        return new Payment
        {
            Id = Guid.CreateVersion7(now),
            PaymentNumber = paymentNumber,
            OrderId = orderId,
            OrderNumber = orderNumber,
            CustomerCompanyId = customerCompanyId,
            CustomerUserId = customerUserId,
            PickupCity = pickupCity,
            DestinationCity = destinationCity,
            Amount = amount,
            Currency = currency,
            QuotationValidUntil = quotationValidUntil,
            Status = PaymentStatus.Pending,
            CreatedAt = now,
        };
    }

    /// <summary>A newer checkout replaced this pending attempt (plan §5.3).</summary>
    public void Expire()
    {
        if (Status != PaymentStatus.Pending)
        {
            throw new InvalidOperationException($"{PaymentNumber} is {Status}, not pending, so it can't expire.");
        }

        Status = PaymentStatus.Expired;
    }

    /// <summary>
    /// Applies a verified PayHere result. The caller has checked <see cref="PaymentRules.Decide"/> returned Apply.
    /// </summary>
    public void ApplyResult(
        PaymentStatus status,
        int statusCode,
        string? payHerePaymentId,
        string? statusMessage,
        string? method,
        string? cardLast4,
        DateTimeOffset now)
    {
        if (PaymentRules.Decide(Status, status) != TransitionDecision.Apply)
        {
            throw new InvalidOperationException($"{PaymentNumber} can't move from {Status} to {status}.");
        }

        Status = status;
        StatusCode = statusCode;
        // The notify is signed but its text fields are PayHere's: cut them to the columns so a long status_message
        // can't fail the save and lose a paid result.
        PayHerePaymentId = PaymentFieldLengths.Truncate(payHerePaymentId, PaymentFieldLengths.PayHerePaymentId) ?? PayHerePaymentId;
        StatusMessage = PaymentFieldLengths.Truncate(statusMessage, PaymentFieldLengths.StatusMessage) ?? StatusMessage;
        Method = PaymentFieldLengths.Truncate(method, PaymentFieldLengths.Method) ?? Method;
        CardLast4 = cardLast4 ?? CardLast4;
        if (PaymentRules.IsFinal(status))
        {
            CompletedAt ??= now;
        }
    }

    /// <summary>The order took the result (see <see cref="OrderRecorded"/>).</summary>
    public void MarkOrderRecorded() => OrderRecorded = true;
}
