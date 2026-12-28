namespace FleetSync.Modules.Payments.Domain;

/// <summary>
/// A payment attempt's status (payments-module-plan.md §3). Stored as its name (DI-14), sent as kebab-case
/// (<c>charged-back</c>). Moves only forward: see <see cref="PaymentRules.Decide"/>.
/// </summary>
internal enum PaymentStatus
{
    /// <summary>Checkout started, or PayHere said pending (status_code 0).</summary>
    Pending,

    /// <summary>Paid (status_code 2).</summary>
    Succeeded,

    /// <summary>Declined or failed (status_code −2).</summary>
    Failed,

    /// <summary>The customer cancelled on PayHere (status_code −1).</summary>
    Cancelled,

    /// <summary>Reversed by the card holder's bank after success (status_code −3).</summary>
    ChargedBack,

    /// <summary>No result within the pending timeout; a newer attempt replaced it (plan §5.3).</summary>
    Expired,

    /// <summary>Later (plan §11): a refund completed.</summary>
    Refunded,
}

/// <summary>What a PayHere notify call did (plan §3, PaymentNotifications.Outcome).</summary>
internal enum NotificationOutcome
{
    /// <summary>Verified and applied to the attempt (and the order).</summary>
    Applied,

    /// <summary>The attempt already had this status: nothing changed.</summary>
    Duplicate,

    /// <summary>A backward move (e.g. failed after succeeded): nothing changed.</summary>
    Ignored,

    /// <summary>Failed verification (signature, merchant, unknown attempt, amount or currency): nothing changed.</summary>
    Rejected,
}

/// <summary>How a PayHere status relates to the attempt's current one.</summary>
internal enum TransitionDecision
{
    Apply,
    Duplicate,
    Ignore,
}
