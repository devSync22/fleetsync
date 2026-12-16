using System.Data.Common;
using System.Text.Json;
using FleetSync.Modules.Orders.Contracts;
using FleetSync.Modules.Orders.Domain;
using FleetSync.Modules.Orders.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FleetSync.Modules.Orders.Application.ForTrips;

/// <summary>
/// The Orders side of <see cref="IOrdersForTrips"/>. Reads use the module's own context; every change runs on the
/// caller's connection and transaction, through the same domain methods the Orders API uses.
/// </summary>
internal sealed class OrdersForTrips(OrdersDbContext db, TimeProvider clock) : IOrdersForTrips
{
    public async Task<IReadOnlyList<TripReadyOrder>> GetTripReadyOrdersAsync(CancellationToken cancellationToken = default)
    {
        var orders = await ReadyOrders()
            .OrderBy(o => o.PickupAt)
            .ToListAsync(cancellationToken);

        return orders.Select(ToReadyOrder).ToList();
    }

    public async Task<TripReadyOrder?> GetTripReadyOrderAsync(string orderNumber, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(orderNumber))
        {
            return null;
        }

        var normalized = orderNumber.Trim().ToUpperInvariant();
        var order = await ReadyOrders().SingleOrDefaultAsync(o => o.OrderNumber == normalized, cancellationToken);
        return order is null ? null : ToReadyOrder(order);
    }

    public async Task<TripOrderFacts?> GetOrderFactsAsync(Guid orderId, CancellationToken cancellationToken = default)
    {
        var order = await db.Orders.AsNoTracking()
            .Include(o => o.Quotations)
            .SingleOrDefaultAsync(o => o.Id == orderId, cancellationToken);
        if (order is null)
        {
            return null;
        }

        return new TripOrderFacts(
            order.Id,
            order.OrderNumber,
            order.CustomerUserId,
            order.Customer.CompanyName,
            order.Customer.ContactName,
            order.Customer.ContactPhone,
            order.Customer.ContactEmail,
            JsonNamingPolicy.KebabCaseLower.ConvertName(order.Status.ToString()),
            JsonNamingPolicy.KebabCaseLower.ConvertName(order.PaymentStatus.ToString()),
            order.CurrentQuotation?.Total);
    }

    public Task<OrderTripResult> MarkTripScheduledAsync(
        Guid orderId, Guid tripId, string tripNumber, Guid coordinatorUserId,
        DbTransaction transaction, CancellationToken cancellationToken = default) =>
        ChangeAsync(orderId, transaction, order => order.CanScheduleTrip,
            (order, now) => order.ScheduleTrip(tripId, tripNumber, coordinatorUserId, now), cancellationToken);

    public Task<OrderTripResult> MarkInProgressAsync(
        Guid orderId, Guid driverUserId, DbTransaction transaction, CancellationToken cancellationToken = default) =>
        ChangeAsync(orderId, transaction, order => order.Status == OrderStatus.TripScheduled,
            (order, now) => order.StartTrip(driverUserId, now), cancellationToken);

    public Task<OrderTripResult> MarkCompletedAsync(
        Guid orderId, Guid driverUserId, DbTransaction transaction, CancellationToken cancellationToken = default) =>
        ChangeAsync(orderId, transaction, order => order.Status == OrderStatus.InProgress,
            (order, now) => order.Complete(driverUserId, now), cancellationToken);

    public Task<OrderTripResult> MarkCancelledAsync(
        Guid orderId, string reason, Guid coordinatorUserId,
        DbTransaction transaction, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        return ChangeAsync(orderId, transaction, order => order.CanBeCancelled,
            (order, now) => order.Cancel(reason, coordinatorUserId, now), cancellationToken);
    }

    /// <summary>Accepted, paid and not yet scheduled: the orders a trip can be created for.</summary>
    private IQueryable<TransportOrder> ReadyOrders() =>
        db.Orders.AsNoTracking()
            .Include(o => o.Quotations)
            .Where(o => o.Status == OrderStatus.Accepted && o.PaymentStatus == OrderPaymentStatus.Paid);

    private async Task<OrderTripResult> ChangeAsync(
        Guid orderId,
        DbTransaction transaction,
        Func<TransportOrder, bool> allowed,
        Action<TransportOrder, DateTimeOffset> change,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transaction);

        await using var shared = await OrdersDbContextOptions.CreateOnTransactionAsync(transaction, cancellationToken);

        // Quotations are loaded because a cancelled paid order records the amount to refund.
        var order = await shared.Orders
            .Include(o => o.Quotations)
            .SingleOrDefaultAsync(o => o.Id == orderId, cancellationToken);
        if (order is null)
        {
            return OrderTripResult.Failed(OrderErrorCodes.NotFound);
        }

        if (!allowed(order))
        {
            return OrderTripResult.Failed(OrderErrorCodes.InvalidTransition);
        }

        change(order, clock.GetUtcNow());

        try
        {
            await shared.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // No row was updated (xmin changed), so the transaction is still usable; the caller rolls it back.
            return OrderTripResult.Failed(OrderErrorCodes.ConcurrentChange);
        }

        return OrderTripResult.Success(order.AwaitsRefund);
    }

    private static TripReadyOrder ToReadyOrder(TransportOrder order)
    {
        var quotation = order.CurrentQuotation
            ?? throw new InvalidOperationException($"{order.OrderNumber} is paid but has no quotation.");

        return new TripReadyOrder(
            order.Id,
            order.OrderNumber,
            order.CustomerUserId,
            order.Customer.CompanyName,
            ToStop(order.Pickup),
            ToStop(order.Destination),
            order.PickupAt,
            order.DeliverBy,
            new OrderCargo(
                JsonNamingPolicy.KebabCaseLower.ConvertName(order.Cargo.Type.ToString()),
                // A customer order's description may be up to 500 characters; the trip keeps a 200-character
                // cargo line, so it gets the cargo name ("Ceramic tiles") instead. Older orders have no name.
                order.Cargo.Name ?? order.Cargo.Description,
                order.Cargo.WeightKg,
                order.Cargo.UnitsCount,
                order.Cargo.UnitsDetail,
                order.Cargo.Handling,
                order.Cargo.Note),
            order.DistanceKm,
            quotation.VehicleType,
            quotation.Total,
            order.ReviewedByUserId);
    }

    private static OrderStop ToStop(Location location) =>
        new(location.Address, location.City, location.ContactName, location.ContactPhone);
}
