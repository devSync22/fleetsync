using System.Text.Json;
using FleetSync.Modules.Orders.Contracts;
using FleetSync.Modules.Orders.Domain;
using FleetSync.Modules.Orders.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FleetSync.Modules.Orders.Application.ForReports;

/// <summary>The Orders side of <see cref="IOrdersForReports"/>: read-only queries on the module's own context.</summary>
internal sealed class OrdersForReports(OrdersDbContext db) : IOrdersForReports
{
    public async Task<IReadOnlyList<ReportOrder>> ListOrdersAsync(
        DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken = default)
    {
        var orders = await db.Orders.AsNoTracking()
            .Include(o => o.Quotations)
            .Where(o => o.CreatedAt >= from && o.CreatedAt < to)
            .OrderBy(o => o.CreatedAt)
            .AsSplitQuery()
            .ToListAsync(cancellationToken);

        return orders.Select(o =>
        {
            var quotation = o.CurrentQuotation;
            var firstSent = o.Quotations.Where(q => q.SentAt is not null).Min(q => q.SentAt);
            var accepted = o.Quotations.Where(q => q.Status == QuotationStatus.Accepted).Max(q => q.RespondedAt);
            return new ReportOrder(
                o.Id,
                o.OrderNumber,
                o.CustomerUserId,
                o.Customer.CompanyName,
                Kebab(o.Status),
                Kebab(o.PaymentStatus),
                o.CreatedAt,
                firstSent,
                accepted,
                quotation?.Total);
        }).ToList();
    }

    public async Task<IReadOnlyList<ReportOrderAmount>> GetOrderAmountsAsync(
        IReadOnlyCollection<Guid> orderIds, CancellationToken cancellationToken = default)
    {
        if (orderIds.Count == 0)
        {
            return [];
        }

        var orders = await db.Orders.AsNoTracking()
            .Include(o => o.Quotations)
            .Where(o => orderIds.Contains(o.Id))
            .AsSplitQuery()
            .ToListAsync(cancellationToken);

        return orders
            .Select(o => new ReportOrderAmount(
                o.Id, o.CustomerUserId, o.CurrentQuotation?.Total, o.PaymentStatus == OrderPaymentStatus.Paid))
            .ToList();
    }

    public async Task<IReadOnlyList<ReportCustomer>> ListCustomersAsync(CancellationToken cancellationToken = default)
    {
        var rows = await db.Orders.AsNoTracking()
            .Select(o => new { o.CustomerUserId, o.Customer.CompanyName, o.CreatedAt })
            .ToListAsync(cancellationToken);

        // The latest company name a customer used, in case it changed between orders.
        return rows
            .GroupBy(r => r.CustomerUserId)
            .Select(g => new ReportCustomer(g.Key, g.MaxBy(r => r.CreatedAt)!.CompanyName))
            .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static string Kebab<T>(T value) where T : struct, Enum =>
        JsonNamingPolicy.KebabCaseLower.ConvertName(value.ToString());
}
