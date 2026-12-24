using FleetSync.Modules.Orders.Contracts;
using FleetSync.Modules.Payments.Domain;
using FleetSync.Modules.Payments.Infrastructure.Persistence;
using static FleetSync.Modules.Payments.UnitTests.InvoiceTestData;

namespace FleetSync.Modules.Payments.UnitTests;

/// <summary>Invoice numbering, the one-invoice-per-payment rule and the charge lines (payments-module-plan.md, Q8).</summary>
public class InvoiceRulesTests
{
    // ───────────── Numbering ─────────────

    [Theory]
    [InlineData(2026, 1, "INV-2026-000001")]
    [InlineData(2026, 123, "INV-2026-000123")]
    [InlineData(2027, 999_999, "INV-2027-999999")]
    [InlineData(2027, 1_234_567, "INV-2027-1234567")]
    public void Numbers_are_INV_year_and_at_least_six_digits(int year, long number, string expected)
    {
        Assert.Equal(expected, InvoiceRules.Format(year, number));
    }

    [Fact]
    public void The_number_year_is_the_Sri_Lankan_year_of_the_payment()
    {
        // 31 Dec 2026 18:29 UTC is 23:59 in Colombo; 18:30 UTC is already 1 Jan 2027 there.
        Assert.Equal(2026, InvoiceNumbers.YearOf(new DateTimeOffset(2026, 12, 31, 18, 29, 0, TimeSpan.Zero)));
        Assert.Equal(2027, InvoiceNumbers.YearOf(new DateTimeOffset(2026, 12, 31, 18, 30, 0, TimeSpan.Zero)));
    }

    [Fact]
    public void The_file_is_named_after_the_invoice()
    {
        Assert.Equal("Invoice_INV-2026-000001.pdf", InvoiceRules.FileName("INV-2026-000001"));
    }

    // ───────────── One invoice per payment (idempotency) ─────────────

    [Fact]
    public void A_succeeded_payment_the_order_recorded_is_invoiced()
    {
        Assert.Equal(InvoiceDecision.Issue, InvoiceRules.Decide(SucceededPayment(), false, false));
    }

    [Fact]
    public void A_payment_that_already_has_an_invoice_is_never_invoiced_again()
    {
        Assert.Equal(InvoiceDecision.AlreadyIssued, InvoiceRules.Decide(SucceededPayment(), paymentHasInvoice: true, orderHasInvoice: true));
    }

    [Fact]
    public void An_order_that_already_has_an_invoice_gets_no_second_one()
    {
        Assert.Equal(InvoiceDecision.AlreadyIssued, InvoiceRules.Decide(SucceededPayment(), paymentHasInvoice: false, orderHasInvoice: true));
    }

    [Fact]
    public void A_payment_that_has_not_succeeded_is_not_invoiced()
    {
        Assert.Equal(InvoiceDecision.NotPaid, InvoiceRules.Decide(PendingPayment(), false, false));

        var failed = PendingPayment();
        failed.ApplyResult(PaymentStatus.Failed, -2, "320027150502", "Declined", "VISA", "1292", PaidAt);
        Assert.Equal(InvoiceDecision.NotPaid, InvoiceRules.Decide(failed, false, false));
    }

    [Fact]
    public void A_success_the_order_could_not_record_is_a_refund_case_without_an_invoice()
    {
        Assert.Equal(InvoiceDecision.OrderNotRecorded, InvoiceRules.Decide(SucceededPayment(orderRecorded: false), false, false));
    }

    // ───────────── Charge lines ─────────────

    [Fact]
    public void Each_quotation_line_becomes_a_charge_in_order()
    {
        var lines = InvoiceRules.Lines(QuotationLines, Total);

        Assert.NotNull(lines);
        Assert.Equal([1, 2, 3, 4], lines.Select(l => l.SortOrder));
        Assert.Equal(QuotationLines.Select(l => l.Label), lines.Select(l => l.Label));
        Assert.Equal(QuotationLines.Select(l => l.Detail), lines.Select(l => l.Detail));
        Assert.Equal(QuotationLines.Select(l => l.Amount), lines.Select(l => l.Amount));
        Assert.Equal(Total, lines.Sum(l => l.Amount));
    }

    [Fact]
    public void Lines_that_do_not_add_up_to_what_was_paid_give_no_invoice()
    {
        Assert.Null(InvoiceRules.Lines(QuotationLines, Total + 1));
    }

    [Fact]
    public void No_lines_give_no_invoice()
    {
        Assert.Null(InvoiceRules.Lines(Array.Empty<OrderInvoiceLine>(), Total));
    }

    // ───────────── Issuing ─────────────

    [Fact]
    public void An_invoice_keeps_a_copy_of_the_order_and_is_dated_when_paid()
    {
        var payment = SucceededPayment();
        var order = Order();

        var invoice = Invoice.Issue(
            "INV-2026-000001", payment, InvoiceRules.Source(order), InvoiceRules.Lines(order.Lines, payment.Amount)!,
            PaidAt.AddDays(30));

        Assert.Equal(PaidAt, invoice.IssuedAt);
        Assert.Equal(payment.Id, invoice.PaymentId);
        Assert.Equal(payment.OrderId, invoice.OrderId);
        Assert.Equal(payment.CustomerCompanyId, invoice.CustomerCompanyId);
        Assert.Equal("PAY-2026-000017", invoice.PaymentNumber);
        Assert.Equal(Total, invoice.Total);
        Assert.Equal("Example Traders (Pvt) Ltd", invoice.BilledCompanyName);
        Assert.Equal("Nimali Fernando", invoice.BilledContactName);
        Assert.Equal("nimali@example.test", invoice.BilledEmail);
        Assert.Equal("Colombo", invoice.PickupCity);
        Assert.Equal("Kandy", invoice.DestinationCity);
        Assert.Equal("Ceramic tiles", invoice.CargoType);
        Assert.Equal(1_250m, invoice.CargoWeightKg);
        Assert.Equal("QUO-2026-0042", invoice.QuotationNumber);
        Assert.Equal("VISA", invoice.CardBrand);
        Assert.Equal("1292", invoice.CardLast4);
        Assert.Equal(4, invoice.Lines.Count);
    }

    [Fact]
    public void A_payment_that_has_not_succeeded_cannot_be_issued()
    {
        var order = Order();

        Assert.Throws<InvalidOperationException>(() => Invoice.Issue(
            "INV-2026-000001", PendingPayment(), InvoiceRules.Source(order), InvoiceRules.Lines(order.Lines, Total)!, PaidAt));
    }
}
