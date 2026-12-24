namespace FleetSync.Modules.Payments;

/// <summary>Settings from the "Payments" configuration section (the PayHere ones are in "Payments:PayHere").</summary>
internal sealed class PaymentsOptions
{
    public const string SectionName = "Payments";

    /// <summary>
    /// How long a pending attempt is reused when the customer starts checkout again (plan §5.3). After that it
    /// becomes expired and a new attempt, with a new PayHere order_id, is created.
    /// </summary>
    public int PendingTimeoutMinutes { get; set; } = 15;

    /// <summary>PayHere notify calls allowed per minute from one IP (its own rate-limit policy, plan §7.5).</summary>
    public int NotifyPermitLimit { get; set; } = 60;
}
