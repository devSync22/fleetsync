using FleetSync.Modules.Orders.Application.CustomerOrders;
using FleetSync.Modules.Orders.Application.CustomerQuotations;
using FleetSync.Modules.Orders.Domain;
using FleetSync.Modules.Orders.Infrastructure.Persistence;
using FleetSync.Modules.Payments.Contracts;
using FleetSync.Modules.Trips.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FleetSync.Modules.Orders.Application.CustomerDashboard;

/// <summary>
/// The customer's Dashboard (customer slice 3): KPI counts, the soonest awaiting quotation, the newest orders, the trip
/// on the road and the newest payments, all for the caller's company. Read-only: no tracking, nothing is saved.
/// The trip card's vehicle, driver and planned window come from the Trips module through <see cref="ITripsForCustomers"/>,
/// the recent payments' invoice numbers from the Payments module through <see cref="IInvoiceLookup"/>.
/// </summary>
internal sealed class CustomerDashboardService(
    OrdersDbContext db, ITripsForCustomers trips, IInvoiceLookup invoices, TimeProvider clock)
{
    public async Task<CustomerDashboardResponse> GetAsync(CustomerContext customer, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var you = new DashboardCustomerResponse(customer.Snapshot.ContactName, customer.Snapshot.CompanyName);

        // Ownership first: every query below starts from the caller's company's orders.
        var mine = db.Orders.AsNoTracking().Where(o => o.CustomerCompanyId == customer.CompanyId);

        var byStatus = await mine
            .GroupBy(o => o.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Status, g => g.Count, cancellationToken);

        if (byStatus.Count == 0)
        {
            return CustomerDashboardRules.Empty(you);
        }

        // Completed this (Sri Lankan) month, and how many of those are paid.
        var (monthStart, monthEnd) = CustomerDashboardRules.MonthBounds(now);
        var completedThisMonth = mine
            .Where(o => o.Status == OrderStatus.Completed && o.ClosedAt >= monthStart && o.ClosedAt < monthEnd);
        var completedCount = await completedThisMonth.CountAsync(cancellationToken);
        var completedPaid = completedCount == 0
            ? 0
            : await completedThisMonth.CountAsync(o => o.PaymentStatus == OrderPaymentStatus.Paid, cancellationToken);

        // Quotations to review: slice 2's "awaiting" rule (each order's current quotation, sent and still valid).
        var awaiting =
            from q in CustomerQuotationTabs.InTab(
                CustomerQuotationTabs.Answerable(db.Quotations.AsNoTracking()), CustomerQuotationTabs.Awaiting, now)
            join o in mine on q.OrderId equals o.Id
            select new { Quotation = q, Order = o };

        var quotationsToReview = await awaiting.CountAsync(cancellationToken);
        var soonest = await awaiting
            .OrderBy(r => r.Quotation.ValidUntil)
            .ThenBy(r => r.Quotation.QuotationNumber)
            .Select(r => new DashboardQuotationResponse(
                r.Order.OrderNumber,
                r.Quotation.QuotationNumber,
                r.Order.Pickup.City,
                r.Order.Destination.City,
                r.Quotation.Total,
                r.Quotation.ValidUntil))
            .FirstOrDefaultAsync(cancellationToken);

        var latestOrders = await mine
            .OrderByDescending(o => o.CreatedAt)
            .ThenByDescending(o => o.OrderNumber)
            .Take(CustomerDashboardRules.LatestOrderCount)
            .Select(o => new DashboardOrderResponse(
                o.OrderNumber,
                o.CreatedAt,
                o.Pickup.City,
                o.Destination.City,
                o.Cargo.Name ?? o.Cargo.Description,
                o.Cargo.WeightKg,
                o.Status))
            .ToListAsync(cancellationToken);

        var activeTrip = await FindActiveTripAsync(mine, cancellationToken);
        var recentPayments = await RecentPaymentsAsync(mine, customer.CompanyId, cancellationToken);

        var kpis = CustomerDashboardRules.Kpis(
            byStatus,
            quotationsToReview,
            completedCount,
            completedPaid);

        return new CustomerDashboardResponse(you, kpis, soonest, latestOrders, activeTrip, recentPayments);
    }

    /// <summary>
    /// The order on the road whose trip started last. Its steps come from the order's history; vehicle, driver and
    /// planned window from its trip, asked only for an order already scoped to the caller's company.
    /// </summary>
    private async Task<DashboardTripResponse?> FindActiveTripAsync(
        IQueryable<TransportOrder> mine, CancellationToken cancellationToken)
    {
        var order = await mine
            .Where(o => o.Status == OrderStatus.InProgress)
            .Select(o => new
            {
                o.Id,
                o.OrderNumber,
                o.TripNumber,
                PickupCity = o.Pickup.City,
                DestinationCity = o.Destination.City,
                StartedAt = db.OrderEvents
                    .Where(e => e.OrderId == o.Id && e.Type == OrderEventType.TripStarted)
                    .Max(e => (DateTimeOffset?)e.OccurredAt),
            })
            .OrderByDescending(o => o.StartedAt)
            .ThenByDescending(o => o.OrderNumber)
            .FirstOrDefaultAsync(cancellationToken);

        if (order is null)
        {
            return null;
        }

        var history = await db.OrderEvents.AsNoTracking()
            .Where(e => e.OrderId == order.Id
                && (e.Type == OrderEventType.TripScheduled
                    || e.Type == OrderEventType.TripStarted
                    || e.Type == OrderEventType.Delivered))
            .Select(e => new { e.Type, e.OccurredAt })
            .ToListAsync(cancellationToken);

        var steps = CustomerDashboardRules.StepTimes(history.Select(e => (e.Type, e.OccurredAt)));

        var trip = await trips.FindForOrderAsync(order.OrderNumber, cancellationToken);

        return CustomerDashboardRules.ActiveTrip(
            order.OrderNumber, order.TripNumber, order.PickupCity, order.DestinationCity, steps, trip);
    }

    /// <summary>
    /// The newest payments, from the orders' payment-received history entries. Only orders still paid count, so a
    /// refunded payment drops off the card. The invoice number comes from the Payments module.
    /// </summary>
    private async Task<IReadOnlyList<DashboardPaymentResponse>> RecentPaymentsAsync(
        IQueryable<TransportOrder> mine, Guid companyId, CancellationToken cancellationToken)
    {
        var payments = await (
                from e in db.OrderEvents.AsNoTracking()
                join o in mine on e.OrderId equals o.Id
                where e.Type == OrderEventType.PaymentReceived
                    && e.Amount != null
                    && o.PaymentStatus == OrderPaymentStatus.Paid
                orderby e.OccurredAt descending, e.Id descending
                select new { OrderId = o.Id, o.OrderNumber, e.OccurredAt, Amount = e.Amount!.Value })
            .Take(CustomerDashboardRules.RecentPaymentCount)
            .ToListAsync(cancellationToken);

        if (payments.Count == 0)
        {
            return [];
        }

        var invoiceNumbers = await invoices.FindNumbersByOrderAsync(
            companyId, payments.Select(p => p.OrderId).Distinct().ToList(), cancellationToken);

        return payments
            .Select(p => new DashboardPaymentResponse(
                p.OrderNumber, p.OccurredAt, p.Amount, invoiceNumbers.GetValueOrDefault(p.OrderId)))
            .ToList();
    }
}
