using FleetSync.Modules.Orders.Application.Abstractions;
using FleetSync.Modules.Orders.Application.Common;
using FleetSync.Modules.Orders.Domain;
using FleetSync.Modules.Orders.Infrastructure.Persistence;

namespace FleetSync.Modules.Orders.Application.CustomerOrders;

/// <summary>Use case "Place Transport Order": the customer submits the New order wizard.</summary>
internal sealed class PlaceOrderService(OrdersDbContext db, IOrderNumbers numbers, TimeProvider clock)
{
    /// <summary>
    /// Saves a validated request as a Pending review order for the caller's company. The time rules were checked by
    /// the validator; they are checked again here with the same clock right before saving, so a pickup that passes in
    /// between is a 400 instead of an exception from <see cref="TransportOrder.Submit"/>.
    /// </summary>
    public async Task<Result<PlacedOrderResponse>> PlaceAsync(
        CustomerContext customer, PlaceOrderRequest request, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var pickupAt = request.PickupAt!.Value.ToUniversalTime();
        var deliverBy = request.DeliverBy?.ToUniversalTime();

        if (pickupAt <= now)
        {
            return OrderErrors.InvalidField("pickupAt", PlaceOrderRequestValidator.PickupPassedMessage);
        }

        if (deliverBy is not null && deliverBy <= pickupAt)
        {
            return OrderErrors.InvalidField("deliverBy", PlaceOrderRequestValidator.DeliverByMessage);
        }

        var order = TransportOrder.Submit(
            await numbers.NextOrderNumberAsync(cancellationToken),
            customer.UserId,
            customer.CompanyId,
            customer.Snapshot,
            PlaceOrderMapping.ToLocation(request.Pickup!),
            PlaceOrderMapping.ToLocation(request.Destination!),
            pickupAt,
            deliverBy,
            PlaceOrderMapping.ToCargo(request.Cargo!),
            // The coordinator chooses the vehicle class when quoting; customers don't pick one.
            requiredVehicleType: null,
            now);

        db.Orders.Add(order);
        await db.SaveChangesAsync(cancellationToken);

        return new PlacedOrderResponse(order.OrderNumber, order.Status, order.CreatedAt);
    }
}
