using FleetSync.Modules.Orders.Application.Common;
using FleetSync.Modules.Orders.Domain;
using FleetSync.Modules.Orders.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FleetSync.Modules.Orders.Application.CustomerOrders;

/// <summary>Use case "View My Orders": the customer's company's orders, one tab at a time, newest first.</summary>
internal sealed class CustomerOrderListService(OrdersDbContext db, TimeProvider clock)
{
    public async Task<CustomerOrderListResponse> ListAsync(
        Guid companyId, CustomerOrderListQuery query, CancellationToken cancellationToken)
    {
        // Ownership first: only the caller's company's orders, whatever the request asks for.
        var mine = db.Orders.AsNoTracking().Where(o => o.CustomerCompanyId == companyId);
        var filtered = ApplySearchAndPeriod(mine, query);

        // Tab counts for the same search and period: one grouped query instead of one per tab.
        var counts = await filtered
            .GroupBy(o => o.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToListAsync(cancellationToken);

        var tabCounts = CustomerOrderTabs.Ids.ToDictionary(
            tab => tab,
            tab => CustomerOrderTabs.Statuses(tab) is { } statuses
                ? counts.Where(c => statuses.Contains(c.Status)).Sum(c => c.Count)
                : counts.Sum(c => c.Count));

        var tab = query.TabOrDefault;
        var tabStatuses = CustomerOrderTabs.Statuses(tab)?.ToArray();
        var inTab = tabStatuses is null ? filtered : filtered.Where(o => tabStatuses.Contains(o.Status));

        var page = query.PageOrDefault;
        var pageSize = query.PageSizeOrDefault;

        var items = await inTab
            .OrderByDescending(o => o.CreatedAt)
            .ThenByDescending(o => o.OrderNumber)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(o => new CustomerOrderListItem(
                o.OrderNumber,
                o.CreatedAt,
                o.Pickup.City,
                o.Destination.City,
                o.PickupAt,
                o.Cargo.Name ?? o.Cargo.Description,
                o.Cargo.Type,
                o.Cargo.WeightKg,
                o.Cargo.UnitsCount,
                o.Status,
                o.PaymentStatus,
                o.Quotations
                    .Where(q => q.Status != QuotationStatus.Draft && q.Status != QuotationStatus.Superseded)
                    .OrderByDescending(q => q.SentAt)
                    .Select(q => (decimal?)q.Total)
                    .FirstOrDefault()))
            .ToListAsync(cancellationToken);

        return new CustomerOrderListResponse(items, page, pageSize, tabCounts[tab], tabCounts);
    }

    /// <summary>The filters that also shape the tab counts: search (order number or either city) and period.</summary>
    private IQueryable<TransportOrder> ApplySearchAndPeriod(IQueryable<TransportOrder> orders, CustomerOrderListQuery query)
    {
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = $"%{EscapeLike(query.Search.Trim())}%";
            orders = orders.Where(o =>
                EF.Functions.ILike(o.OrderNumber, pattern, "\\")
                || EF.Functions.ILike(o.Pickup.City, pattern, "\\")
                || EF.Functions.ILike(o.Destination.City, pattern, "\\"));
        }

        if (CustomerOrderPeriods.FirstDay(query.PeriodOrDefault, LocalTime.Today(clock)) is { } firstDay)
        {
            var from = LocalTime.DayBounds(firstDay).Start;
            orders = orders.Where(o => o.CreatedAt >= from);
        }

        return orders;
    }

    private static string EscapeLike(string text) =>
        text.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
}
