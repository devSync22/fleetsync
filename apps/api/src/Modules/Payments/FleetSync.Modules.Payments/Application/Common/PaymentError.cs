using System.Diagnostics.CodeAnalysis;
using Microsoft.AspNetCore.Http;

namespace FleetSync.Modules.Payments.Application.Common;

/// <summary>
/// An expected failure, returned instead of thrown. The endpoint layer turns it into an RFC 9457 ProblemDetails
/// response whose <see cref="Code"/> is sent as "errorCode" (payments-module-plan.md §4).
/// </summary>
internal sealed record PaymentError(
    string Code,
    int StatusCode,
    string Title,
    string Detail,
    IReadOnlyDictionary<string, object?>? Extensions = null);

/// <summary>Catalogue of every error the Payments module returns.</summary>
internal static class PaymentErrors
{
    /// <summary>Same code as the Orders customer endpoints, so the web handles both the same way (DI-04).</summary>
    public static PaymentError CustomerProfileMissing() => new(
        "orders.customer_profile_missing",
        StatusCodes.Status403Forbidden,
        "Customer profile missing",
        "Your account isn't linked to an active customer company, so you can't make payments. Contact FleetSync support.");

    /// <summary>Unknown order, or another company's (same code as the Orders customer endpoints).</summary>
    public static PaymentError OrderNotFound(string orderNumber) => new(
        "orders.not_found",
        StatusCodes.Status404NotFound,
        "Order not found",
        $"Order {orderNumber} was not found.");

    public static PaymentError NotFound(string paymentNumber) => new(
        "payments.not_found",
        StatusCodes.Status404NotFound,
        "Payment not found",
        $"Payment {paymentNumber} was not found.");

    /// <summary>Unknown invoice number, or another company's invoice.</summary>
    public static PaymentError InvoiceNotFound(string invoiceNumber) => new(
        "payments.invoice_not_found",
        StatusCodes.Status404NotFound,
        "Invoice not found",
        $"Invoice {invoiceNumber} was not found.");

    public static PaymentError AlreadyPaid(string orderNumber) => new(
        "payments.already_paid",
        StatusCodes.Status409Conflict,
        "Already paid",
        $"{orderNumber} has already been paid.");

    public static PaymentError NotPayable(string orderNumber, string orderStatus) => new(
        "payments.not_payable",
        StatusCodes.Status409Conflict,
        "Not payable",
        $"{orderNumber} is {orderStatus}, so it can't be paid. Only an order with an accepted quotation can be paid.",
        new Dictionary<string, object?> { ["orderStatus"] = orderStatus });

    /// <summary>DI-47: an accepted quotation is payable until its validUntil.</summary>
    public static PaymentError QuotationExpired(string orderNumber) => new(
        "payments.quotation_expired",
        StatusCodes.Status409Conflict,
        "Quotation expired",
        $"The accepted quotation for {orderNumber} has expired, so it can't be paid. The coordinator will send a new quotation.");

    public static PaymentError GatewayUnavailable() => new(
        "payments.gateway_unavailable",
        StatusCodes.Status503ServiceUnavailable,
        "Card payments unavailable",
        "Card payments aren't available right now. Please try again later.");
}

/// <summary>The outcome of an operation that returns a <typeparamref name="T"/> on success.</summary>
internal readonly struct Result<T>
{
    private Result(T? value, PaymentError? error)
    {
        Value = value;
        Error = error;
    }

    public T? Value { get; }

    public PaymentError? Error { get; }

    [MemberNotNullWhen(true, nameof(Value))]
    [MemberNotNullWhen(false, nameof(Error))]
    public bool IsSuccess => Error is null;

    public static implicit operator Result<T>(T value) => new(value, null);

    public static implicit operator Result<T>(PaymentError error) => new(default, error);
}
