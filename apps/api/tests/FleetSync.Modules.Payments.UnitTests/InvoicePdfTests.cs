using FleetSync.Modules.Payments.Application.Invoices;
using FleetSync.Modules.Payments.Infrastructure.Invoices;
using UglyToad.PdfPig;
using static FleetSync.Modules.Payments.UnitTests.InvoiceTestData;

namespace FleetSync.Modules.Payments.UnitTests;

/// <summary>The invoice PDF renders and shows what the customer paid (payments-module-plan.md, "As built (invoices)").</summary>
public class InvoicePdfTests
{
    private static readonly InvoiceOptions Company = new()
    {
        CompanyName = "Example Logistics (Pvt) Ltd",
        CompanyAddress = "1 Example Street, Colombo 03",
        CompanyPhone = "+94 11 000 0000",
        CompanyEmail = "billing@example.test",
    };

    [Fact]
    public void The_pdf_is_generated_with_the_invoice_number_lines_and_total()
    {
        var pdf = InvoicePdf.Render(IssuedInvoice("INV-2026-000001"), Company);

        Assert.Equal("%PDF"u8.ToArray(), pdf[..4]);
        var text = TextOf(pdf, out var pages);
        Assert.Equal(1, pages);
        Assert.Contains("INV-2026-000001", text);
        Assert.Contains("Total paid", text);
        Assert.Contains("LKR 27,660.00", text);
        Assert.Contains("18,500.00", text);
        Assert.Contains("Base fare", text);
        Assert.Contains("ORD-1103", text);
        Assert.Contains("QUO-2026-0042", text);
        Assert.Contains("PAY-2026-000017", text);
        Assert.Contains("VISA ending 1292", text);
        Assert.Contains("Example Traders (Pvt) Ltd", text);
        Assert.Contains("Example Logistics (Pvt) Ltd", text);
        Assert.Contains("billing@example.test", text);
        Assert.Contains("24 Dec 2026, 14:05", text);
        Assert.Contains("Page 1 of 1", text);
    }

    [Fact]
    public void Empty_company_details_are_left_out()
    {
        var pdf = InvoicePdf.Render(IssuedInvoice(), new InvoiceOptions { CompanyName = "Example Logistics (Pvt) Ltd" });

        var text = TextOf(pdf, out _);
        Assert.Contains("Example Logistics (Pvt) Ltd", text);
        Assert.DoesNotContain("billing@example.test", text);
        Assert.DoesNotContain("+94 11", text);
    }

    [Fact]
    public void It_renders_with_no_company_details_at_all()
    {
        var pdf = InvoicePdf.Render(IssuedInvoice(), new InvoiceOptions());

        Assert.Contains("INV-2026-000001", TextOf(pdf, out _));
    }

    [Theory]
    [InlineData("27660", "27,660.00")]
    [InlineData("1234567.5", "1,234,567.50")]
    [InlineData("0.4", "0.40")]
    public void Amounts_have_two_decimals_and_thousands_separators(string amount, string expected)
    {
        Assert.Equal(expected, InvoicePdf.Amount(decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture)));
    }

    [Fact]
    public void Dates_and_times_are_Sri_Lankan()
    {
        // 18:45 UTC on 31 Dec is 00:15 on 1 Jan in Colombo.
        var instant = new DateTimeOffset(2026, 12, 31, 18, 45, 0, TimeSpan.Zero);
        Assert.Equal("1 Jan 2027", InvoicePdf.Date(instant));
        Assert.Equal("1 Jan 2027, 00:15", InvoicePdf.DateTime(instant));
        Assert.Equal("24 Sep 2026", InvoicePdf.Date(new DateTimeOffset(2026, 9, 24, 6, 0, 0, TimeSpan.Zero)));
    }

    [Theory]
    [InlineData("VISA", "1292", "VISA ending 1292")]
    [InlineData(null, "1292", "Ending 1292")]
    [InlineData("VISA", null, null)]
    public void The_card_line(string? brand, string? last4, string? expected)
    {
        Assert.Equal(expected, InvoicePdf.Card(brand, last4));
    }

    /// <summary>All words on all pages, separated by spaces.</summary>
    private static string TextOf(byte[] pdf, out int pages)
    {
        using var document = PdfDocument.Open(pdf);
        pages = document.NumberOfPages;
        return string.Join(' ', document.GetPages().SelectMany(p => p.GetWords()).Select(w => w.Text));
    }
}
