namespace FleetSync.Modules.Payments.Domain;

/// <summary>The payment status rules, as pure functions (payments-module-plan.md §3 and §5; unit-tested on their own).</summary>
internal static class PaymentRules
{
    /// <summary>
    /// PayHere's <c>status_code</c> → our status (Checkout API: 2 success, 0 pending, −1 canceled, −2 failed,
    /// −3 chargedback); null for anything else.
    /// </summary>
    public static PaymentStatus? FromStatusCode(int statusCode) => statusCode switch
    {
        2 => PaymentStatus.Succeeded,
        0 => PaymentStatus.Pending,
        -1 => PaymentStatus.Cancelled,
        -2 => PaymentStatus.Failed,
        -3 => PaymentStatus.ChargedBack,
        _ => null,
    };

    /// <summary>
    /// Forward-only moves: <c>pending → succeeded | failed | cancelled | expired</c>, <c>succeeded → charged-back |
    /// refunded</c>, and <c>expired → succeeded</c> (PayHere reporting success late: the money was taken). The same
    /// status again is a duplicate; anything else is ignored.
    /// </summary>
    public static TransitionDecision Decide(PaymentStatus current, PaymentStatus incoming)
    {
        if (current == incoming)
        {
            return TransitionDecision.Duplicate;
        }

        var allowed = (current, incoming) switch
        {
            (PaymentStatus.Pending, PaymentStatus.Succeeded or PaymentStatus.Failed or PaymentStatus.Cancelled or PaymentStatus.Expired) => true,
            (PaymentStatus.Expired, PaymentStatus.Succeeded) => true,
            (PaymentStatus.Succeeded, PaymentStatus.ChargedBack or PaymentStatus.Refunded) => true,
            _ => false,
        };

        return allowed ? TransitionDecision.Apply : TransitionDecision.Ignore;
    }

    /// <summary>The statuses that end an attempt and set <c>CompletedAt</c> the first time.</summary>
    public static bool IsFinal(PaymentStatus status) =>
        status is PaymentStatus.Succeeded or PaymentStatus.Failed or PaymentStatus.Cancelled;

    /// <summary>
    /// The last four digits of PayHere's masked <c>card_no</c> (<c>************4564</c> → <c>4564</c>); null when it
    /// doesn't end in four digits. Nothing else of the card is kept.
    /// </summary>
    public static string? CardLast4(string? maskedCardNumber)
    {
        var trimmed = maskedCardNumber?.Trim();
        if (trimmed is not { Length: >= 4 })
        {
            return null;
        }

        var last4 = trimmed[^4..];
        return last4.All(char.IsAsciiDigit) ? last4 : null;
    }
}
