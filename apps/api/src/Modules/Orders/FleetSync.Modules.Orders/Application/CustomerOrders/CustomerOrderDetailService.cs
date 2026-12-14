using FleetSync.Modules.Orders.Application.Common;
using FleetSync.Modules.Orders.Domain;
using FleetSync.Modules.Orders.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FleetSync.Modules.Orders.Application.CustomerOrders;

/// <summary>
/// The cargo as the customer entered it. <see cref="CargoType"/> is what is carried ("Ceramic tiles"),
/// <see cref="Packing"/> how it is packed, <see cref="Handling"/> the ticked needs as ids ("fragile").
/// </summary>
internal sealed record CustomerCargoResponse(
    string CargoType,
    CargoType Packing,
    string Description,
    decimal WeightKg,
    int UnitsCount,
    string? UnitsDetail,
    IReadOnlyList<string> Handling,
    string? Note);

/// <summary>
/// The current quotation as the customer sees it. Unlike the coordinator's view it has no view counts: those
/// record the customer's own visits for the coordinator.
/// </summary>
internal sealed record CustomerQuotationResponse(
    string QuotationNumber,
    QuotationStatus Status,
    VehicleType VehicleType,
    IReadOnlyList<QuotationLineResponse> Lines,
    decimal Total,
    DateTimeOffset ValidUntil,
    string? MessageToCustomer,
    DateTimeOffset? SentAt,
    DateTimeOffset? RespondedAt,
    string? DeclineReason);

/// <summary>
/// Everything the customer's Order details page needs, as raw values. No coordinator-only fields (quotation draft,
/// view counts, reviewer). The trip is its number only until the Trips module offers more (customer slice 1).
/// </summary>
internal sealed record CustomerOrderDetailResponse(
    string OrderNumber,
    OrderStatus Status,
    OrderPaymentStatus PaymentStatus,
    DateTimeOffset CreatedAt,
    CustomerResponse Customer,
    LocationResponse Pickup,
    DateTimeOffset PickupAt,
    LocationResponse Destination,
    DateTimeOffset? DeliverBy,
    CustomerCargoResponse Cargo,
    decimal? Amount,
    CustomerQuotationResponse? Quotation,
    string? TripNumber,
    DateTimeOffset? ClosedAt,
    IReadOnlyList<OrderEventResponse> History);

/// <summary>Use case "View Order Details" for a customer: one order of the caller's company.</summary>
internal sealed class CustomerOrderDetailService(OrdersDbContext db)
{
    /// <summary>The order, if it belongs to <paramref name="companyId"/>; another company's order is a 404 like an unknown one.</summary>
    public async Task<Result<CustomerOrderDetailResponse>> GetAsync(
        Guid companyId, string orderNumber, CancellationToken cancellationToken)
    {
        var number = orderNumber.Trim().ToUpperInvariant();
        var order = await db.Orders
            .AsNoTracking()
            .AsSplitQuery()
            .Include(o => o.Quotations)
            .Include(o => o.Events)
            .SingleOrDefaultAsync(o => o.CustomerCompanyId == companyId && o.OrderNumber == number, cancellationToken);

        return order is null ? OrderErrors.NotFound(orderNumber) : ToResponse(order);
    }

    internal static CustomerOrderDetailResponse ToResponse(TransportOrder order)
    {
        var quotation = order.CurrentQuotation;
        return new CustomerOrderDetailResponse(
            order.OrderNumber,
            order.Status,
            order.PaymentStatus,
            order.CreatedAt,
            order.Customer.ToResponse(),
            order.Pickup.ToResponse(),
            order.PickupAt,
            order.Destination.ToResponse(),
            order.DeliverBy,
            ToResponse(order.Cargo),
            quotation?.Total,
            quotation is null ? null : ToResponse(quotation),
            order.TripNumber,
            order.ClosedAt,
            [.. order.Events.OrderBy(e => e.OccurredAt).Select(e => e.ToResponse())]);
    }

    internal static CustomerCargoResponse ToResponse(CargoDetails cargo) => new(
        cargo.Name ?? cargo.Description,
        cargo.Type,
        cargo.Description,
        cargo.WeightKg,
        cargo.UnitsCount,
        cargo.UnitsDetail,
        PlaceOrderMapping.ToIds(cargo.HandlingFlags),
        cargo.Note);

    internal static CustomerQuotationResponse ToResponse(FareQuotation quotation) => new(
        quotation.QuotationNumber,
        quotation.Status,
        quotation.VehicleType,
        [.. quotation.Lines.OrderBy(l => l.SortOrder).Select(l => new QuotationLineResponse(l.Kind, l.Label, l.Detail, l.Amount))],
        quotation.Total,
        quotation.ValidUntil,
        quotation.MessageToCustomer,
        quotation.SentAt,
        quotation.RespondedAt,
        quotation.DeclineReason);
}
