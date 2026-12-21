namespace FleetSync.Modules.Orders.Contracts;

/// <summary>
/// What the Reports module reads from Orders (reports-plan.md §2). Read-only; amounts are LKR.
/// </summary>
public interface IOrdersForReports
{
    /// <summary>Orders submitted in [<paramref name="from"/>, <paramref name="to"/>), oldest first.</summary>
    Task<IReadOnlyList<ReportOrder>> ListOrdersAsync(
        DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken = default);

    /// <summary>The fare and payment state of these orders (the ones that exist).</summary>
    Task<IReadOnlyList<ReportOrderAmount>> GetOrderAmountsAsync(
        IReadOnlyCollection<Guid> orderIds, CancellationToken cancellationToken = default);

    /// <summary>Every customer who has placed an order, by company name, for the report filter.</summary>
    Task<IReadOnlyList<ReportCustomer>> ListCustomersAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// An order as reports see it. <see cref="Status"/> and <see cref="PaymentStatus"/> are the API's kebab-case values
/// ("pending-review", "awaiting-payment"). <see cref="QuotedTotal"/> is the current quotation's total, null before a
/// quotation is sent.
/// </summary>
public sealed record ReportOrder(
    Guid OrderId,
    string OrderNumber,
    Guid CustomerUserId,
    string CustomerName,
    string Status,
    string PaymentStatus,
    DateTimeOffset SubmittedAt,
    DateTimeOffset? QuotationSentAt,
    DateTimeOffset? AcceptedAt,
    decimal? QuotedTotal);

/// <summary>The fare of an order (current quotation total) and whether it is paid.</summary>
public sealed record ReportOrderAmount(Guid OrderId, Guid CustomerUserId, decimal? Total, bool IsPaid);

/// <summary>A customer for the report filter.</summary>
public sealed record ReportCustomer(Guid CustomerUserId, string Name);
