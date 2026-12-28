using FleetSync.Modules.Orders.Contracts;

namespace FleetSync.Modules.Payments.Domain;

/// <summary>Whether a payment gets an invoice now (see <see cref="InvoiceRules.Decide"/>).</summary>
internal enum InvoiceDecision
{
    /// <summary>Succeeded, the order took it, and there is no invoice yet.</summary>
    Issue,

    /// <summary>The payment (or its order) already has one: never a second invoice.</summary>
    AlreadyIssued,

    /// <summary>Not succeeded (pending, failed, cancelled…): nothing was paid.</summary>
    NotPaid,

    /// <summary>Succeeded but the order couldn't take it (paid by another attempt, cancelled): a refund case, no invoice.</summary>
    OrderNotRecorded,
}

/// <summary>The invoice rules (payments-module-plan.md, "As built (invoices)", Q8), free of the database.</summary>
internal static class InvoiceRules
{
    /// <summary>"INV-2026-000001": the Sri Lankan year of the payment and the invoice sequence number, at least six digits.</summary>
    public static string Format(int year, long number) => $"INV-{year}-{number:D6}";

    /// <summary>
    /// One invoice per succeeded payment whose order recorded it. <paramref name="paymentHasInvoice"/> and
    /// <paramref name="orderHasInvoice"/> say whether one exists already (the unique indexes enforce the same).
    /// </summary>
    public static InvoiceDecision Decide(Payment payment, bool paymentHasInvoice, bool orderHasInvoice)
    {
        if (paymentHasInvoice || orderHasInvoice)
        {
            return InvoiceDecision.AlreadyIssued;
        }

        if (payment.Status != PaymentStatus.Succeeded || payment.CompletedAt is null)
        {
            return InvoiceDecision.NotPaid;
        }

        return payment.OrderRecorded ? InvoiceDecision.Issue : InvoiceDecision.OrderNotRecorded;
    }

    /// <summary>
    /// The invoice's charges: each accepted-quotation line in its order, numbered from 1. Null when they don't add up
    /// to what was paid, so an invoice never shows lines that disagree with its total.
    /// </summary>
    public static IReadOnlyList<InvoiceLine>? Lines(IReadOnlyList<OrderInvoiceLine> quotationLines, decimal paid)
    {
        if (quotationLines.Count == 0 || quotationLines.Sum(l => l.Amount) != paid)
        {
            return null;
        }

        return quotationLines
            .Select((line, index) => new InvoiceLine(index + 1, line.Label, line.Detail, line.Amount))
            .ToList();
    }

    /// <summary>The order's details that an invoice keeps.</summary>
    public static InvoiceSource Source(OrderInvoiceDetails order) => new(
        order.CustomerCompanyName,
        order.ContactName,
        order.ContactEmail,
        order.PickupAddress,
        order.PickupCity,
        order.DestinationAddress,
        order.DestinationCity,
        order.PickupAt,
        order.CargoType,
        order.CargoWeightKg,
        order.QuotationNumber);

    /// <summary>"Invoice_INV-2026-000001.pdf".</summary>
    public static string FileName(string invoiceNumber) => $"Invoice_{invoiceNumber}.pdf";
}
