using System.Globalization;
using FleetSync.Modules.Payments.Application.Common;
using FleetSync.Modules.Payments.Application.Invoices;
using FleetSync.Modules.Payments.Domain;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace FleetSync.Modules.Payments.Infrastructure.Invoices;

/// <summary>
/// Writes an issued <see cref="Invoice"/> as an A4 PDF (QuestPDF, Community licence, like Reports). Layout agreed for
/// KAN-269 (payments-module-plan.md, "As built (invoices)"): navy band with a green line, the FleetSync logo and the
/// company details from <see cref="InvoiceOptions"/>, "Invoice" with a "Paid" badge, the invoice facts, billed-to and
/// trip, one row per quotation line, "Total paid", the payment box and a footer. Dates and times are Sri Lankan; amounts
/// have two decimals and thousands separators.
/// </summary>
internal static class InvoicePdf
{
    public const string ContentType = "application/pdf";

    // FleetSync brand colours (the logo's navy and green) and neutral greys.
    private const string Navy = "#111827";
    private const string Green = "#66CC77";
    private const string Muted = "#6B7280";
    private const string Border = "#E5E7EB";
    private const string LightGrey = "#F3F4F6";

    private const float SideMargin = 40;

    private const string LogoResource = "FleetSync.Modules.Payments.Invoices.logo-icon.svg";

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    private static readonly Lazy<SvgImage> Logo = new(() =>
    {
        using var stream = typeof(InvoicePdf).Assembly.GetManifestResourceStream(LogoResource)
                           ?? throw new InvalidOperationException($"The embedded resource {LogoResource} is missing.");
        using var reader = new StreamReader(stream);
        return SvgImage.FromText(reader.ReadToEnd());
    });

    static InvoicePdf()
    {
        // Free for individuals, students and organisations under USD 1M revenue (questpdf.com/license).
        QuestPDF.Settings.License = LicenseType.Community;
        // Use a fallback glyph instead of failing on a character the font lacks.
        QuestPDF.Settings.ThrowOnMissingTextGlyphs = false;
    }

    public static byte[] Render(Invoice invoice, InvoiceOptions company) =>
        Document.Create(document => document.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(0);
                page.DefaultTextStyle(style => style.FontSize(10).FontColor(Navy));

                page.Header().Element(header => Header(header, invoice, company));
                page.Content().PaddingHorizontal(SideMargin).PaddingTop(20).PaddingBottom(20)
                    .Element(content => Content(content, invoice));
                page.Footer().Element(Footer);
            }))
            .WithMetadata(new DocumentMetadata
            {
                Title = $"Invoice {invoice.InvoiceNumber}",
                Author = string.IsNullOrWhiteSpace(company.CompanyName) ? "FleetSync" : company.CompanyName,
                Subject = $"Invoice {invoice.InvoiceNumber} for {invoice.OrderNumber}",
            })
            .GeneratePdf();

    /// <summary>"27,660.00".</summary>
    public static string Amount(decimal amount) => amount.ToString("N2", Invariant);

    /// <summary>"24 Dec 2026" in Sri Lanka.</summary>
    public static string Date(DateTimeOffset instant) =>
        TimeZoneInfo.ConvertTime(instant, LocalTime.Zone).ToString("d MMM yyyy", Invariant);

    /// <summary>"24 Dec 2026, 14:05" in Sri Lanka.</summary>
    public static string DateTime(DateTimeOffset instant) =>
        TimeZoneInfo.ConvertTime(instant, LocalTime.Zone).ToString("d MMM yyyy, HH:mm", Invariant);

    /// <summary>"VISA ending 1292", "Ending 1292", or null when PayHere sent no card number.</summary>
    public static string? Card(string? brand, string? last4) =>
        string.IsNullOrWhiteSpace(last4)
            ? null
            : string.IsNullOrWhiteSpace(brand) ? $"Ending {last4}" : $"{brand} ending {last4}";

    // ---- Header --------------------------------------------------------------------------------------------------

    private static void Header(IContainer container, Invoice invoice, InvoiceOptions company) =>
        container.Column(column =>
        {
            column.Item().Height(14).Background(Navy);
            column.Item().Height(3).Background(Green);

            column.Item().PaddingHorizontal(SideMargin).PaddingTop(22).Row(row =>
            {
                row.RelativeItem().Column(left =>
                {
                    left.Item().Row(brand =>
                    {
                        brand.ConstantItem(30).Height(30).Svg(Logo.Value);
                        brand.AutoItem().PaddingLeft(8).AlignMiddle().Text(text =>
                        {
                            text.Span("Fleet").FontSize(18).Bold().FontColor(Navy);
                            text.Span("Sync").FontSize(18).Bold().FontColor(Green);
                        });
                    });

                    var details = new[] { company.CompanyName, company.CompanyAddress, company.CompanyPhone, company.CompanyEmail }
                        .Where(value => !string.IsNullOrWhiteSpace(value))
                        .ToList();
                    if (details.Count > 0)
                    {
                        left.Item().PaddingTop(8).Column(lines =>
                        {
                            lines.Spacing(1);
                            for (var i = 0; i < details.Count; i++)
                            {
                                var line = lines.Item().Text(details[i]!.Trim()).FontSize(9);
                                if (i == 0 && !string.IsNullOrWhiteSpace(company.CompanyName))
                                {
                                    line.SemiBold();
                                }
                                else
                                {
                                    line.FontColor(Muted);
                                }
                            }
                        });
                    }
                });

                row.AutoItem().AlignRight().Column(right =>
                {
                    right.Item().AlignRight().Text("Invoice").FontSize(26).Bold();
                    right.Item().PaddingTop(6).AlignRight()
                        .Background(Green).PaddingVertical(3).PaddingHorizontal(12)
                        .Text("Paid").FontSize(10).Bold().FontColor(Navy);
                });
            });
        });

    // ---- Content -------------------------------------------------------------------------------------------------

    private static void Content(IContainer container, Invoice invoice) =>
        container.Column(column =>
        {
            column.Spacing(18);

            // Invoice facts.
            column.Item().Background(LightGrey).Padding(12).Row(row =>
            {
                Fact(row.RelativeItem(), "Invoice no.", invoice.InvoiceNumber);
                Fact(row.RelativeItem(), "Issued", Date(invoice.IssuedAt));
                Fact(row.RelativeItem(), "Order number", invoice.OrderNumber);
            });

            // Billed to | Trip.
            column.Item().Row(row =>
            {
                row.Spacing(24);
                row.RelativeItem().Column(billed =>
                {
                    Heading(billed, "Billed to");
                    billed.Item().Text(invoice.BilledCompanyName).SemiBold();
                    billed.Item().Text(invoice.BilledContactName);
                    billed.Item().Text(invoice.BilledEmail).FontColor(Muted);
                });

                row.RelativeItem().Column(trip =>
                {
                    Heading(trip, "Trip");
                    trip.Item().Text($"{invoice.PickupCity} – {invoice.DestinationCity}").SemiBold();
                    trip.Item().Text($"From {invoice.PickupAddress}").FontSize(9).FontColor(Muted);
                    trip.Item().Text($"To {invoice.DestinationAddress}").FontSize(9).FontColor(Muted);
                    trip.Item().PaddingTop(4).Text($"Pickup: {DateTime(invoice.PickupAt)}");
                    trip.Item().Text($"Cargo: {invoice.CargoType} · {invoice.CargoWeightKg.ToString("#,0.##", Invariant)} kg");
                    trip.Item().Text($"Quotation: {invoice.QuotationNumber}");
                });
            });

            // Charges.
            column.Item().Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.RelativeColumn(3);
                    columns.RelativeColumn(4);
                    columns.ConstantColumn(110);
                });

                table.Header(header =>
                {
                    HeaderCell(header.Cell(), "Description");
                    HeaderCell(header.Cell(), "Detail");
                    HeaderCell(header.Cell(), "Amount (LKR)", alignRight: true);
                });

                foreach (var line in invoice.Lines.OrderBy(l => l.SortOrder))
                {
                    BodyCell(table.Cell()).Text(line.Label);
                    BodyCell(table.Cell()).Text(line.Detail ?? string.Empty).FontColor(Muted);
                    BodyCell(table.Cell()).AlignRight().Text(Amount(line.Amount));
                }
            });

            column.Item().AlignRight().Width(240).Column(total =>
            {
                total.Item().LineHorizontal(1.5f).LineColor(Green);
                total.Item().PaddingTop(8).Row(row =>
                {
                    row.RelativeItem().Text("Total paid").FontSize(12).SemiBold();
                    row.AutoItem().Text($"{invoice.Currency} {Amount(invoice.Total)}").FontSize(12).Bold();
                });
            });

            // Payment.
            column.Item().Border(1).BorderColor(Border).Padding(12).Row(row =>
            {
                Fact(row.RelativeItem(), "Method", "Card · PayHere");
                if (Card(invoice.CardBrand, invoice.CardLast4) is { } card)
                {
                    Fact(row.RelativeItem(), "Card", card);
                }

                Fact(row.RelativeItem(), "Paid on", DateTime(invoice.IssuedAt));
                Fact(row.RelativeItem(), "Reference", invoice.PaymentNumber);
            });
        });

    private static void Fact(IContainer container, string label, string value) =>
        container.Column(fact =>
        {
            fact.Item().Text(label).FontSize(8).FontColor(Muted);
            fact.Item().PaddingTop(2).Text(value).SemiBold();
        });

    private static void Heading(ColumnDescriptor column, string text) =>
        column.Item().PaddingBottom(4).Text(text.ToUpperInvariant()).FontSize(8).SemiBold().FontColor(Muted).LetterSpacing(0.05f);

    private static void HeaderCell(IContainer cell, string text, bool alignRight = false)
    {
        var padded = cell.Background(Navy).PaddingVertical(7).PaddingHorizontal(8);
        (alignRight ? padded.AlignRight() : padded).Text(text).FontSize(9).SemiBold().FontColor(Colors.White);
    }

    private static IContainer BodyCell(IContainer cell) =>
        cell.BorderBottom(1).BorderColor(Border).PaddingVertical(7).PaddingHorizontal(8);

    // ---- Footer --------------------------------------------------------------------------------------------------

    private static void Footer(IContainer container) =>
        container.Background(LightGrey).PaddingHorizontal(SideMargin).PaddingVertical(14).Row(row =>
        {
            row.RelativeItem().Column(text =>
            {
                text.Item().Text("Thank you for choosing FleetSync.").FontSize(9).SemiBold();
                text.Item().Text("Generated automatically after a successful online payment.").FontSize(8).FontColor(Muted);
            });

            row.AutoItem().AlignBottom().Text(text =>
            {
                text.DefaultTextStyle(style => style.FontSize(8).FontColor(Muted));
                text.Span("Page ");
                text.CurrentPageNumber();
                text.Span(" of ");
                text.TotalPages();
            });
        });
}
