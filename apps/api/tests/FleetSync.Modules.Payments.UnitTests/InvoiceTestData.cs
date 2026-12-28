using FleetSync.Modules.Orders.Contracts;
using FleetSync.Modules.Payments.Domain;

namespace FleetSync.Modules.Payments.UnitTests;

/// <summary>A paid order and its payment, as the invoice tests use them (made-up customer, no real data).</summary>
internal static class InvoiceTestData
{
    /// <summary>24 Dec 2026, 14:05 in Sri Lanka.</summary>
    public static readonly DateTimeOffset PaidAt = new(2026, 12, 24, 8, 35, 0, TimeSpan.Zero);

    public static readonly IReadOnlyList<OrderInvoiceLine> QuotationLines =
    [
        new("Base fare", "Colombo – Kandy, 115 km", 18_500m),
        new("Load charge", "5 t", 3_000m),
        new("Loading and unloading", null, 1_600m),
        new("Tolls and fees", "Southern Expressway", 4_560m),
    ];

    public const decimal Total = 27_660m;

    public static OrderInvoiceDetails Order(IReadOnlyList<OrderInvoiceLine>? lines = null) => new(
        Guid.NewGuid(),
        "ORD-1103",
        "Example Traders (Pvt) Ltd",
        "Nimali Fernando",
        "nimali@example.test",
        "12 Flower Road, Colombo 07",
        "Colombo",
        "45 Peradeniya Road, Kandy",
        "Kandy",
        new DateTimeOffset(2027, 1, 5, 2, 30, 0, TimeSpan.Zero),
        "Ceramic tiles",
        1_250m,
        "QUO-2026-0042",
        Total,
        lines ?? QuotationLines);

    /// <summary>A payment that succeeded at <see cref="PaidAt"/>; the order recorded it unless told otherwise.</summary>
    public static Payment SucceededPayment(bool orderRecorded = true, decimal amount = Total)
    {
        var payment = Payment.Start(
            "PAY-2026-000017", Guid.NewGuid(), "ORD-1103", Guid.NewGuid(), Guid.NewGuid(),
            "Colombo", "Kandy", amount, "LKR", PaidAt.AddDays(3), PaidAt.AddMinutes(-4));
        payment.ApplyResult(PaymentStatus.Succeeded, 2, "320027150501", "Successfully completed the payment.", "VISA", "1292", PaidAt);
        if (orderRecorded)
        {
            payment.MarkOrderRecorded();
        }

        return payment;
    }

    public static Payment PendingPayment() => Payment.Start(
        "PAY-2026-000018", Guid.NewGuid(), "ORD-1105", Guid.NewGuid(), Guid.NewGuid(),
        "Galle", "Matara", Total, "LKR", null, PaidAt);

    public static Invoice IssuedInvoice(string number = "INV-2026-000001")
    {
        var payment = SucceededPayment();
        var order = Order();
        return Domain.Invoice.Issue(
            number, payment, InvoiceRules.Source(order), InvoiceRules.Lines(order.Lines, payment.Amount)!, PaidAt.AddSeconds(2));
    }
}
