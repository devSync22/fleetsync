using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace FleetSync.Modules.Payments.Infrastructure.PayHere;

/// <summary>
/// PayHere's checkout hash and notify signature (payments-module-plan.md §7.1–7.2, from PayHere's Checkout API page,
/// https://support.payhere.lk/api-&amp;-mobile-sdk/checkout-api). MD5 is PayHere's choice, not ours. Server only:
/// the merchant secret never leaves the API, and the results are never logged.
/// </summary>
internal static class PayHereSignature
{
    /// <summary>
    /// The amount as PayHere signs it: two decimals, a dot, no thousands separator, whatever the server's culture
    /// (3750 → "3750.00", 1234567.5 → "1234567.50"). The same text must go in the checkout form's <c>amount</c> field.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Not above zero, or has fractions of a cent (LKR is decimal(18,2)).</exception>
    public static string FormatAmount(decimal amount)
    {
        if (amount <= 0)
            throw new ArgumentOutOfRangeException(nameof(amount), amount, "A PayHere amount must be above zero.");
        if (decimal.Round(amount, 2) != amount)
            throw new ArgumentOutOfRangeException(nameof(amount), amount, "A PayHere amount can't have fractions of a cent.");

        return amount.ToString("0.00", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// The checkout hash:
    /// <c>UPPER(MD5(merchant_id + order_id + amount + currency + UPPER(MD5(merchant_secret))))</c>,
    /// with the amount formatted by <see cref="FormatAmount"/>.
    /// </summary>
    public static string CheckoutHash(string merchantId, string orderId, decimal amount, string currency, string merchantSecret)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(merchantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(orderId);
        ArgumentException.ThrowIfNullOrWhiteSpace(currency);
        ArgumentException.ThrowIfNullOrWhiteSpace(merchantSecret);

        return UpperMd5(merchantId + orderId + FormatAmount(amount) + currency + UpperMd5(merchantSecret));
    }

    /// <summary>
    /// The signature PayHere's notify should carry:
    /// <c>UPPER(MD5(merchant_id + order_id + payhere_amount + payhere_currency + status_code + UPPER(MD5(merchant_secret))))</c>.
    /// Every value is the posted text <b>as received</b> (the exact <c>payhere_amount</c> string, not re-formatted).
    /// </summary>
    public static string NotifySignature(
        string merchantId,
        string orderId,
        string payhereAmount,
        string payhereCurrency,
        string statusCode,
        string merchantSecret)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(merchantSecret);

        return UpperMd5(merchantId + orderId + payhereAmount + payhereCurrency + statusCode + UpperMd5(merchantSecret));
    }

    /// <summary>
    /// True when the posted <c>md5sig</c> matches <see cref="NotifySignature"/>. Compared in constant time; missing
    /// fields or a missing signature are simply invalid. Only after this passes may the amount and currency be compared
    /// with the stored attempt (plan §5.2).
    /// </summary>
    public static bool IsValidNotify(
        string? merchantId,
        string? orderId,
        string? payhereAmount,
        string? payhereCurrency,
        string? statusCode,
        string? md5sig,
        string merchantSecret)
    {
        if (string.IsNullOrEmpty(merchantId) || string.IsNullOrEmpty(orderId) || string.IsNullOrEmpty(payhereAmount)
            || string.IsNullOrEmpty(payhereCurrency) || string.IsNullOrEmpty(statusCode) || string.IsNullOrEmpty(md5sig))
            return false;

        var expected = NotifySignature(merchantId, orderId, payhereAmount, payhereCurrency, statusCode, merchantSecret);
        return CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(expected),
            Encoding.ASCII.GetBytes(md5sig.Trim().ToUpperInvariant()));
    }

    private static string UpperMd5(string value) =>
        Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(value)));
}
