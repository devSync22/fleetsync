using FleetSync.Modules.Orders.Application.Common;
using FleetSync.Modules.Orders.Contracts;
using FleetSync.Modules.Orders.Domain;
using FleetSync.Modules.Orders.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FleetSync.Modules.Orders.Application.ForChat;

/// <summary>The Orders side of <see cref="IOrdersForChat"/> (DI-45): read-only queries on the module's own context.</summary>
internal sealed class OrdersForChat(OrdersDbContext db) : IOrdersForChat
{
    public async Task<ChatOrderFacts?> FindAsync(string orderNumber, CancellationToken cancellationToken = default)
    {
        var number = orderNumber.Trim().ToUpperInvariant();
        var order = await db.Orders.AsNoTracking()
            .SingleOrDefaultAsync(o => o.OrderNumber == number, cancellationToken);
        return order is null ? null : ToFacts(order);
    }

    public async Task<IReadOnlyList<ChatOrderFacts>> ListForCustomerAsync(
        Guid customerUserId, CancellationToken cancellationToken = default)
    {
        var orders = await db.Orders.AsNoTracking()
            .Where(o => o.CustomerUserId == customerUserId)
            .OrderByDescending(o => o.CreatedAt)
            .ToListAsync(cancellationToken);
        return orders.Select(ToFacts).ToList();
    }

    private static ChatOrderFacts ToFacts(TransportOrder order) => new(
        order.Id,
        order.OrderNumber,
        order.CustomerUserId,
        order.Customer.CompanyName,
        order.ReviewedByUserId,
        order.Pickup.City,
        order.Destination.City,
        ApiValues.Kebab(order.Status));
}
