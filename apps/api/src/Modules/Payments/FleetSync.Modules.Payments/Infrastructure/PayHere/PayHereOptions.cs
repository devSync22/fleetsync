namespace FleetSync.Modules.Payments.Infrastructure.PayHere;

/// <summary>
/// Settings from the "Payments:PayHere" configuration section (payments-module-plan.md §7.3). The merchant id and
/// secret come from <c>dotnet user-secrets</c> on developer machines and from <c>Payments__PayHere__*</c>
/// environment variables on the hosted VMs, never from appsettings or git.
/// </summary>
internal sealed class PayHereOptions
{
    public const string SectionName = "Payments:PayHere";

    /// <summary>PayHere's merchant id (not secret: it is posted from the browser with every checkout).</summary>
    public string MerchantId { get; set; } = string.Empty;

    /// <summary>
    /// The merchant secret PayHere issues per approved domain. Secret: it signs every checkout and notify. Never log it,
    /// send it to the browser, or put it in an error message.
    /// </summary>
    public string MerchantSecret { get; set; } = string.Empty;

    /// <summary>True sends customers to PayHere's sandbox. Defaults to true so a missing setting never takes real money.</summary>
    public bool Sandbox { get; set; } = true;

    /// <summary>
    /// Where PayHere posts the result. PayHere can't reach localhost: locally use an ngrok URL (plan §8); hosted
    /// environments need HTTPS.
    /// </summary>
    public string NotifyUrl { get; set; } = "http://localhost:5215/api/payments/payhere/notify";

    /// <summary>The web's result page; <c>{paymentNumber}</c> and <c>{orderNumber}</c> are replaced.</summary>
    public string ReturnUrl { get; set; } = "http://localhost:5173/customer/payments/{paymentNumber}";

    /// <summary>Where PayHere sends the customer back after cancelling; same placeholders.</summary>
    public string CancelUrl { get; set; } = "http://localhost:5173/customer/quotations/{orderNumber}/pay";

    /// <summary>True when both the merchant id and secret are set, so checkout and notify can run.</summary>
    public bool IsConfigured => !string.IsNullOrWhiteSpace(MerchantId) && !string.IsNullOrWhiteSpace(MerchantSecret);

    /// <summary>Kept free of the secret in case the options object is ever logged or shown in a debugger.</summary>
    public override string ToString() =>
        $"PayHere(MerchantId={MerchantId}, MerchantSecret={(string.IsNullOrEmpty(MerchantSecret) ? "<empty>" : "<set>")}, Sandbox={Sandbox})";
}
