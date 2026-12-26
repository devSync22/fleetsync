using System.Text.Json.Serialization;
using FleetSync.Modules.Orders.Contracts;
using FleetSync.Modules.Payments.Application.Common;
using FleetSync.Modules.Payments.Domain;
using FleetSync.Modules.Payments.Infrastructure.PayHere;

namespace FleetSync.Modules.Payments.Application.Checkout;

/// <summary>
/// <c>POST /api/customer/orders/{orderNumber}/payments</c>: the attempt and the payload for
/// <c>payhere.startPayment</c> (plan §4.1). 201 for a new attempt, 200 for the open one reused.
/// </summary>
internal sealed record CheckoutResponse(
    string PaymentNumber,
    string OrderNumber,
    PaymentStatus Status,
    decimal Amount,
    string Currency,
    PayHereCheckout Checkout);

/// <summary>
/// The object the PayHere JavaScript SDK takes as it is, so its keys are PayHere's snake_case names. <see cref="Amount"/>
/// is the exact text that was hashed (two decimals, no separators); <see cref="Hash"/> is built on the server only.
/// </summary>
internal sealed record PayHereCheckout(
    [property: JsonPropertyName("sandbox")] bool Sandbox,
    [property: JsonPropertyName("merchant_id")] string MerchantId,
    [property: JsonPropertyName("return_url")] string ReturnUrl,
    [property: JsonPropertyName("cancel_url")] string CancelUrl,
    [property: JsonPropertyName("notify_url")] string NotifyUrl,
    [property: JsonPropertyName("order_id")] string OrderId,
    [property: JsonPropertyName("items")] string Items,
    [property: JsonPropertyName("amount")] string Amount,
    [property: JsonPropertyName("currency")] string Currency,
    [property: JsonPropertyName("hash")] string Hash,
    [property: JsonPropertyName("first_name")] string FirstName,
    [property: JsonPropertyName("last_name")] string LastName,
    [property: JsonPropertyName("email")] string Email,
    [property: JsonPropertyName("phone")] string Phone,
    [property: JsonPropertyName("address")] string Address,
    [property: JsonPropertyName("city")] string City,
    [property: JsonPropertyName("country")] string Country,
    [property: JsonPropertyName("custom_1")] string Custom1);

/// <summary>The checkout rules, as pure functions (plan §5.1 and §5.3; unit-tested on their own).</summary>
internal static class CheckoutRules
{
    /// <summary>PayHere needs a billing country; every FleetSync customer is in Sri Lanka.</summary>
    public const string BillingCountry = "Sri Lanka";

    /// <summary>First and last name sent to PayHere when the account's name is blank.</summary>
    public const string FallbackName = "Customer";

    /// <summary>
    /// Why the order can't be paid now, or null when it can: already paid; not accepted and waiting for a payment;
    /// or the accepted quotation is past its validity (DI-47, proposed default).
    /// </summary>
    public static PaymentError? Check(PayableOrder order, DateTimeOffset now)
    {
        if (order.IsPaid)
        {
            return PaymentErrors.AlreadyPaid(order.OrderNumber);
        }

        if (!order.IsPayable || order.Amount is not > 0)
        {
            return PaymentErrors.NotPayable(order.OrderNumber, order.OrderStatus);
        }

        if (order.QuotationValidUntil is { } validUntil && validUntil <= now)
        {
            return PaymentErrors.QuotationExpired(order.OrderNumber);
        }

        return null;
    }

    /// <summary>A pending attempt younger than the timeout is returned again instead of starting a new one.</summary>
    public static bool IsReusable(Payment attempt, DateTimeOffset now, TimeSpan pendingTimeout) =>
        attempt.Status == PaymentStatus.Pending && attempt.CreatedAt > now - pendingTimeout;

    /// <summary>
    /// PayHere wants a first and a last name: the first word and the rest ("Dilini Perera" → Dilini / Perera). A
    /// one-word name is used for both.
    /// </summary>
    public static (string First, string Last) SplitName(string fullName)
    {
        var parts = fullName.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts.Length switch
        {
            0 => (FallbackName, FallbackName),
            1 => (parts[0], parts[0]),
            _ => (parts[0], parts[1]),
        };
    }

    /// <summary>"077 214 5590" → "0772145590".</summary>
    public static string Phone(string? phone) =>
        new((phone ?? string.Empty).Where(c => char.IsAsciiDigit(c) || c == '+').ToArray());

    /// <summary>"{paymentNumber}" and "{orderNumber}" in a configured URL.</summary>
    public static string Url(string template, string paymentNumber, string orderNumber) =>
        template.Replace("{paymentNumber}", Uri.EscapeDataString(paymentNumber), StringComparison.Ordinal)
            .Replace("{orderNumber}", Uri.EscapeDataString(orderNumber), StringComparison.Ordinal);

    /// <summary>
    /// The signed payload for an attempt. Billing contact from the signed-in customer (phone falling back to the
    /// order's contact), address and city from the order's pickup (plan §13, question 5 default).
    /// </summary>
    public static PayHereCheckout Payload(
        Payment attempt, PayingCustomer customer, PayableOrder order, PayHereOptions payHere)
    {
        var (first, last) = SplitName(customer.FullName);
        return new PayHereCheckout(
            payHere.Sandbox,
            payHere.MerchantId,
            Url(payHere.ReturnUrl, attempt.PaymentNumber, attempt.OrderNumber),
            Url(payHere.CancelUrl, attempt.PaymentNumber, attempt.OrderNumber),
            payHere.NotifyUrl,
            attempt.PaymentNumber,
            $"Transport order {attempt.OrderNumber}",
            PayHereSignature.FormatAmount(attempt.Amount),
            attempt.Currency,
            PayHereSignature.CheckoutHash(
                payHere.MerchantId, attempt.PaymentNumber, attempt.Amount, attempt.Currency, payHere.MerchantSecret),
            first,
            last,
            customer.Email,
            Phone(customer.Phone ?? order.ContactPhone),
            order.PickupAddress,
            order.PickupCity,
            BillingCountry,
            attempt.OrderNumber);
    }
}
