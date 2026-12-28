using FleetSync.Modules.Orders.Domain;
using FleetSync.Modules.Orders.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FleetSync.Modules.Orders.Application.CustomerQuotations;

/// <summary>The customer's Quotations page: the company's current quotations, one tab at a time.</summary>
internal sealed class CustomerQuotationListService(OrdersDbContext db, TimeProvider clock)
{
    public async Task<CustomerQuotationListResponse> ListAsync(
        Guid companyId, CustomerQuotationListQuery query, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();

        // Ownership first: only the caller's company's orders, and only each order's current quotation.
        var rows =
            from q in CustomerQuotationTabs.Answerable(db.Quotations.AsNoTracking())
            join o in db.Orders.AsNoTracking() on q.OrderId equals o.Id
            where o.CustomerCompanyId == companyId
            select new { Quotation = q, Order = o };

        // Tab counts: one grouped query on the stored status and whether the validity has passed.
        var groups = await rows
            .GroupBy(r => new { r.Quotation.Status, Past = r.Quotation.ValidUntil <= now })
            .Select(g => new { g.Key.Status, g.Key.Past, Count = g.Count() })
            .ToListAsync(cancellationToken);

        var tabCounts = CustomerQuotationTabs.Ids.ToDictionary(tab => tab, _ => 0);
        foreach (var group in groups)
        {
            tabCounts[CustomerQuotationTabs.All] += group.Count;
            tabCounts[CustomerQuotationTabs.TabOf(group.Status, group.Past)] += group.Count;
        }

        var tab = query.TabOrDefault;
        var inTab = CustomerQuotationTabs.InTab(rows.Select(r => r.Quotation), tab, now);
        var ordered = tab == CustomerQuotationTabs.Awaiting
            ? inTab.OrderBy(q => q.ValidUntil).ThenBy(q => q.QuotationNumber)
            : inTab.OrderByDescending(q => q.SentAt).ThenByDescending(q => q.QuotationNumber);

        var page = query.PageOrDefault;
        var pageSize = query.PageSizeOrDefault;

        var items = await (
                from q in ordered.Skip((page - 1) * pageSize).Take(pageSize)
                join o in db.Orders.AsNoTracking() on q.OrderId equals o.Id
                select new CustomerQuotationListItem(
                    o.OrderNumber,
                    q.QuotationNumber,
                    o.Pickup.City,
                    o.Destination.City,
                    q.SentAt,
                    q.ValidUntil,
                    q.Total,
                    q.Status == QuotationStatus.Sent && q.ValidUntil <= now ? QuotationStatus.Expired : q.Status,
                    o.PaymentStatus))
            .ToListAsync(cancellationToken);

        // The page sorts by the same keys; the join above doesn't keep the order, so sort the page again.
        items = tab == CustomerQuotationTabs.Awaiting
            ? [.. items.OrderBy(i => i.ValidUntil).ThenBy(i => i.QuotationNumber, StringComparer.Ordinal)]
            : [.. items.OrderByDescending(i => i.SentAt).ThenByDescending(i => i.QuotationNumber, StringComparer.Ordinal)];

        var soonest = await (
                from q in CustomerQuotationTabs.InTab(rows.Select(r => r.Quotation), CustomerQuotationTabs.Awaiting, now)
                join o in db.Orders.AsNoTracking() on q.OrderId equals o.Id
                orderby q.ValidUntil
                select new SoonestAwaitingResponse(o.OrderNumber, q.ValidUntil))
            .FirstOrDefaultAsync(cancellationToken);

        return new CustomerQuotationListResponse(items, page, pageSize, tabCounts[tab], tabCounts, soonest);
    }
}
