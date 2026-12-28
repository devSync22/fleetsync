namespace FleetSync.Modules.Payments.Domain;

/// <summary>
/// The invoice for a paid order (payments-module-plan.md, "As built (invoices)", Q8): one per succeeded payment, issued
/// when PayHere confirms it. Everything the PDF shows is copied here when it is issued, so a later change to the order
/// or the customer never changes an issued invoice. Its date is the payment's date (<see cref="IssuedAt"/>).
/// </summary>
internal sealed class Invoice
{
    private readonly List<InvoiceLine> _lines = [];

    private Invoice()
    {
    }

    public Guid Id { get; private set; }

    /// <summary>"INV-2026-000001", from its own sequence; the year is the Sri Lankan year of <see cref="IssuedAt"/>.</summary>
    public string InvoiceNumber { get; private set; } = string.Empty;

    /// <summary>The succeeded payment (unique: never two invoices for one payment).</summary>
    public Guid PaymentId { get; private set; }

    /// <summary>"PAY-2026-000123": the reference printed on the invoice.</summary>
    public string PaymentNumber { get; private set; } = string.Empty;

    /// <summary>The Orders order (unique: one invoice per paid order; no foreign key across schemas, ADR-0002).</summary>
    public Guid OrderId { get; private set; }

    public string OrderNumber { get; private set; } = string.Empty;

    /// <summary>Every customer query filters by it.</summary>
    public Guid CustomerCompanyId { get; private set; }

    /// <summary>The payment's completion time.</summary>
    public DateTimeOffset IssuedAt { get; private set; }

    /// <summary>What was paid (the payment's amount, equal to the lines' sum).</summary>
    public decimal Total { get; private set; }

    public string Currency { get; private set; } = string.Empty;

    // Billed to

    public string BilledCompanyName { get; private set; } = string.Empty;

    public string BilledContactName { get; private set; } = string.Empty;

    public string BilledEmail { get; private set; } = string.Empty;

    // Trip

    public string PickupAddress { get; private set; } = string.Empty;

    public string PickupCity { get; private set; } = string.Empty;

    public string DestinationAddress { get; private set; } = string.Empty;

    public string DestinationCity { get; private set; } = string.Empty;

    public DateTimeOffset PickupAt { get; private set; }

    /// <summary>What is carried ("Ceramic tiles").</summary>
    public string CargoType { get; private set; } = string.Empty;

    public decimal CargoWeightKg { get; private set; }

    public string QuotationNumber { get; private set; } = string.Empty;

    // Payment

    /// <summary>The card brand PayHere reported (VISA, MASTER…), if any.</summary>
    public string? CardBrand { get; private set; }

    public string? CardLast4 { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public IReadOnlyList<InvoiceLine> Lines => _lines;

    /// <summary>
    /// Issues the invoice for a succeeded payment. The caller has checked <see cref="InvoiceRules.Decide"/> returned
    /// Issue and built the lines with <see cref="InvoiceRules.Lines"/>.
    /// </summary>
    public static Invoice Issue(
        string invoiceNumber, Payment payment, InvoiceSource source, IReadOnlyList<InvoiceLine> lines, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(invoiceNumber);
        if (payment.Status != PaymentStatus.Succeeded || payment.CompletedAt is not { } paidAt)
        {
            throw new InvalidOperationException($"{payment.PaymentNumber} hasn't succeeded, so it can't be invoiced.");
        }

        if (lines.Count == 0)
        {
            throw new ArgumentException("An invoice needs at least one line.", nameof(lines));
        }

        var invoice = new Invoice
        {
            Id = Guid.CreateVersion7(now),
            InvoiceNumber = invoiceNumber,
            PaymentId = payment.Id,
            PaymentNumber = payment.PaymentNumber,
            OrderId = payment.OrderId,
            OrderNumber = payment.OrderNumber,
            CustomerCompanyId = payment.CustomerCompanyId,
            IssuedAt = paidAt,
            Total = payment.Amount,
            Currency = payment.Currency,
            BilledCompanyName = source.CompanyName,
            BilledContactName = source.ContactName,
            BilledEmail = source.Email,
            PickupAddress = source.PickupAddress,
            PickupCity = source.PickupCity,
            DestinationAddress = source.DestinationAddress,
            DestinationCity = source.DestinationCity,
            PickupAt = source.PickupAt,
            CargoType = source.CargoType,
            CargoWeightKg = source.CargoWeightKg,
            QuotationNumber = source.QuotationNumber,
            CardBrand = payment.Method,
            CardLast4 = payment.CardLast4,
            CreatedAt = now,
        };
        invoice._lines.AddRange(lines);
        return invoice;
    }
}

/// <summary>One charge on the invoice: an accepted-quotation line ("Base fare" · "Colombo → Kandy" · 18,500.00).</summary>
internal sealed class InvoiceLine
{
    private InvoiceLine()
    {
    }

    public InvoiceLine(int sortOrder, string label, string? detail, decimal amount)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        SortOrder = sortOrder;
        Label = label;
        Detail = string.IsNullOrWhiteSpace(detail) ? null : detail;
        Amount = amount;
    }

    public Guid InvoiceId { get; private set; }

    /// <summary>1, 2, 3… in the quotation's order; with <see cref="InvoiceId"/> the key.</summary>
    public int SortOrder { get; private set; }

    public string Label { get; private set; } = string.Empty;

    public string? Detail { get; private set; }

    public decimal Amount { get; private set; }
}

/// <summary>The order's side of an invoice, as Orders reported it when the invoice was issued.</summary>
internal sealed record InvoiceSource(
    string CompanyName,
    string ContactName,
    string Email,
    string PickupAddress,
    string PickupCity,
    string DestinationAddress,
    string DestinationCity,
    DateTimeOffset PickupAt,
    string CargoType,
    decimal CargoWeightKg,
    string QuotationNumber);
