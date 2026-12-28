namespace FleetSync.Modules.Payments.Domain;

/// <summary>
/// Column lengths for the values PayHere sends us. <c>PaymentsDbContext</c> uses them
/// for <c>HasMaxLength</c>, and the entities truncate to them, so a long value from the notify URL can't fail the save.
/// </summary>
internal static class PaymentFieldLengths
{
    /// <summary><c>Payments.PayHerePaymentId</c>.</summary>
    public const int PayHerePaymentId = 30;

    /// <summary><c>Payments.StatusMessage</c>: PayHere's <c>status_message</c>.</summary>
    public const int StatusMessage = 200;

    /// <summary><c>Payments.Method</c>: VISA, MASTER, AMEX…</summary>
    public const int Method = 20;

    /// <summary><c>PaymentNotifications.PayHereOrderId</c> and <c>PayHerePaymentId</c>, kept as sent.</summary>
    public const int NotifiedId = 50;

    /// <summary><c>PaymentNotifications.StatusCode</c> and <c>Currency</c>, kept as sent.</summary>
    public const int NotifiedCode = 10;

    /// <summary><c>PaymentNotifications.Amount</c>, kept as sent.</summary>
    public const int NotifiedAmount = 30;

    /// <summary><c>PaymentNotifications.Reason</c>.</summary>
    public const int Reason = 200;

    /// <summary>Cuts a value to <paramref name="max"/> characters; null stays null.</summary>
    public static string? Truncate(string? value, int max) =>
        value is null ? null : value.Length <= max ? value : value[..max];
}
