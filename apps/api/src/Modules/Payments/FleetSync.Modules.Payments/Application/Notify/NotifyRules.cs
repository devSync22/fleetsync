using System.Globalization;
using FleetSync.Modules.Payments.Domain;
using FleetSync.Modules.Payments.Infrastructure.PayHere;
using Microsoft.AspNetCore.Http;

namespace FleetSync.Modules.Payments.Application.Notify;

/// <summary>
/// The fields of a PayHere notify (Checkout API, "Verifying the Payment Status"), as posted. The card holder name and
/// expiry are deliberately not read; only the last four digits of the masked card number are kept.
/// </summary>
internal sealed record NotifyForm(
    string MerchantId,
    string OrderId,
    string? PaymentId,
    string Amount,
    string Currency,
    string StatusCode,
    string Md5Sig,
    string? Method,
    string? StatusMessage,
    string? CardNo)
{
    /// <summary>
    /// The form's fields, or null when a field the signature needs is missing (merchant_id, order_id, payhere_amount,
    /// payhere_currency, status_code, md5sig): that call gets 400 and nothing else happens.
    /// </summary>
    public static NotifyForm? From(IFormCollection form)
    {
        string? Get(string key) => form.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value.ToString())
            ? value.ToString().Trim()
            : null;

        var merchantId = Get("merchant_id");
        var orderId = Get("order_id");
        var amount = Get("payhere_amount");
        var currency = Get("payhere_currency");
        var statusCode = Get("status_code");
        var md5sig = Get("md5sig");
        if (merchantId is null || orderId is null || amount is null || currency is null || statusCode is null || md5sig is null)
        {
            return null;
        }

        return new NotifyForm(
            merchantId, orderId, Get("payment_id"), amount, currency, statusCode, md5sig,
            Get("method"), Get("status_message"), Get("card_no"));
    }
}

/// <summary>The notify checks, as pure functions (plan §5.2; unit-tested on their own). Reasons are fixed texts.</summary>
internal static class NotifyRules
{
    public const string NotConfigured = "PayHere isn't configured in this environment.";
    public const string BadSignature = "The md5sig doesn't match.";
    public const string UnknownMerchant = "The merchant_id isn't ours.";
    public const string UnknownPayment = "No payment has this order_id.";
    public const string AmountMismatch = "Amount or currency doesn't match the attempt.";
    public const string UnknownStatus = "Unknown status_code.";
    public const string PaymentIdInUse = "This payment_id is already on another payment.";

    /// <summary>
    /// Signature first (with the posted values as received, compared in constant time), then the merchant. Null when
    /// both pass.
    /// </summary>
    public static string? CheckSignature(NotifyForm form, PayHereOptions payHere)
    {
        if (!payHere.IsConfigured)
        {
            return NotConfigured;
        }

        if (!PayHereSignature.IsValidNotify(
                form.MerchantId, form.OrderId, form.Amount, form.Currency, form.StatusCode, form.Md5Sig,
                payHere.MerchantSecret))
        {
            return BadSignature;
        }

        return form.MerchantId == payHere.MerchantId.Trim() ? null : UnknownMerchant;
    }

    /// <summary>
    /// The posted amount (as a decimal) and currency must be the attempt's: a valid signature for another amount is
    /// never applied.
    /// </summary>
    public static string? CheckAmount(NotifyForm form, Payment attempt)
    {
        var amountMatches = decimal.TryParse(form.Amount, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount)
            && amount == attempt.Amount;
        return amountMatches && string.Equals(form.Currency, attempt.Currency, StringComparison.Ordinal) ? null : AmountMismatch;
    }

    /// <summary>The posted status_code and the status it means; null for a code PayHere doesn't document.</summary>
    public static (int Code, PaymentStatus Status)? Status(NotifyForm form) =>
        int.TryParse(form.StatusCode, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var code)
        && PaymentRules.FromStatusCode(code) is { } status
            ? (code, status)
            : null;
}
