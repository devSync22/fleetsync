using System.Data.Common;

namespace FleetSync.Modules.Orders.Contracts;

/// <summary>
/// What the Payments module needs from Orders (payments-module-plan.md §6.1): whether an order can be paid and for
/// how much, and recording a card payment's result on the order.
/// <para>
/// <see cref="RecordPaymentAsync"/> changes the order <b>inside the caller's database transaction</b>, like
/// <see cref="IOrdersForTrips"/>: Payments begins a transaction on its own connection, saves the payment attempt,
/// passes the transaction here, and commits or rolls back both together. It doesn't throw for expected failures; check
/// <see cref="OrderPaymentResult.Succeeded"/>.
/// </para>
/// </summary>
public interface IOrdersForPayments
{
    /// <summary>
    /// The order's payment facts, or null when the order doesn't exist or belongs to another company (the caller
    /// answers 404). Any order number case ("ord-1103") is accepted.
    /// </summary>
    Task<PayableOrder?> GetPayableAsync(
        string orderNumber, Guid customerCompanyId, CancellationToken cancellationToken = default);

    /// <summary>
    /// A card payment for the order succeeded or failed (PayHere's <paramref name="payHerePaymentId"/>): the order's
    /// payment becomes <c>paid</c> or <c>payment-failed</c> and its history gets <c>payment-received</c> or
    /// <c>payment-failed</c> at <paramref name="at"/>. Fails with <see cref="OrderErrorCodes.NotPayable"/> when the order
    /// no longer waits for a payment (already paid, cancelled…).
    /// </summary>
    Task<OrderPaymentResult> RecordPaymentAsync(
        Guid orderId, bool succeeded, string? payHerePaymentId, DateTimeOffset at,
        DbTransaction transaction, CancellationToken cancellationToken = default);

    /// <summary>
    /// What an invoice shows about a paid order (payments-module-plan.md, "As built (invoices)"): the customer, the trip
    /// and the accepted quotation with its lines. Null when the order doesn't exist or has no accepted quotation.
    /// Payments copies these values onto the invoice when it is issued, so the invoice stays as issued.
    /// </summary>
    Task<OrderInvoiceDetails?> GetInvoiceDetailsAsync(Guid orderId, CancellationToken cancellationToken = default);
}

/// <summary>
/// An order as checkout sees it. <see cref="OrderStatus"/> and <see cref="PaymentStatus"/> are the Orders API values
/// (<c>accepted</c>, <c>awaiting-payment</c>…). <see cref="IsPayable"/> is the order's side of the rule: accepted and
/// waiting for a payment (<c>awaiting-payment</c> or <c>payment-failed</c>); the quotation's validity (DI-47) is left
/// to the caller, which has its own error for it. <see cref="IsPaid"/> is true once the order's payment is <c>paid</c>,
/// so callers never compare the status text. Amount, quotation number and validity are the accepted quotation's,
/// null when there is none.
/// </summary>
public sealed record PayableOrder(
    Guid OrderId,
    string OrderNumber,
    string OrderStatus,
    string PaymentStatus,
    bool IsPaid,
    bool IsPayable,
    decimal? Amount,
    string Currency,
    string? QuotationNumber,
    DateTimeOffset? QuotationValidUntil,
    string PickupAddress,
    string PickupCity,
    string DestinationCity,
    string? ContactPhone);

/// <summary>The outcome of <see cref="IOrdersForPayments.RecordPaymentAsync"/>.</summary>
public sealed record OrderPaymentResult(bool Succeeded, string? ErrorCode)
{
    public static OrderPaymentResult Success() => new(true, null);

    public static OrderPaymentResult Failed(string errorCode) => new(false, errorCode);
}

/// <summary>
/// A paid order as its invoice shows it. <see cref="CargoType"/> is what is carried ("Ceramic tiles"); the lines are the
/// accepted quotation's, in their order, and add up to <see cref="QuotationTotal"/>.
/// </summary>
public sealed record OrderInvoiceDetails(
    Guid OrderId,
    string OrderNumber,
    string CustomerCompanyName,
    string ContactName,
    string ContactEmail,
    string PickupAddress,
    string PickupCity,
    string DestinationAddress,
    string DestinationCity,
    DateTimeOffset PickupAt,
    string CargoType,
    decimal CargoWeightKg,
    string QuotationNumber,
    decimal QuotationTotal,
    IReadOnlyList<OrderInvoiceLine> Lines);

/// <summary>One accepted-quotation line: "Base fare" · "Colombo → Kandy, 115 km" · 18,500.00.</summary>
public sealed record OrderInvoiceLine(string Label, string? Detail, decimal Amount);
