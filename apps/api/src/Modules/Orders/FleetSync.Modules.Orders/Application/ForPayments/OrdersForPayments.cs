using System.Data.Common;
using System.Text.Json;
using FleetSync.Modules.Orders.Contracts;
using FleetSync.Modules.Orders.Domain;
using FleetSync.Modules.Orders.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FleetSync.Modules.Orders.Application.ForPayments;

/// <summary>
/// The Orders side of <see cref="IOrdersForPayments"/> (payments-module-plan.md §6.1). Reads use the module's own
/// context without tracking; recording a payment runs on the caller's connection and transaction, through
/// <see cref="TransportOrder.RecordPayment"/>, so the order's payment status and history are exactly what they were
/// before the Payments module existed (the customer dashboard reads those history entries).
/// </summary>
internal sealed class OrdersForPayments(OrdersDbContext db) : IOrdersForPayments
{
    /// <summary>Every quotation is in LKR (DI-27).</summary>
    private const string Currency = "LKR";

    public async Task<PayableOrder?> GetPayableAsync(
        string orderNumber, Guid customerCompanyId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(orderNumber))
        {
            return null;
        }

        var normalized = orderNumber.Trim().ToUpperInvariant();

        // Ownership in the query: another company's order is simply not found.
        var order = await db.Orders.AsNoTracking()
            .Include(o => o.Quotations)
            .SingleOrDefaultAsync(
                o => o.OrderNumber == normalized && o.CustomerCompanyId == customerCompanyId, cancellationToken);

        return order is null ? null : ToPayable(order);
    }

    public async Task<OrderPaymentResult> RecordPaymentAsync(
        Guid orderId, bool succeeded, string? payHerePaymentId, DateTimeOffset at,
        DbTransaction transaction, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(transaction);

        await using var shared = await OrdersDbContextOptions.CreateOnTransactionAsync(transaction, cancellationToken);

        // Quotations are loaded because the history entry records the quotation's total.
        var order = await shared.Orders
            .Include(o => o.Quotations)
            .SingleOrDefaultAsync(o => o.Id == orderId, cancellationToken);
        if (order is null)
        {
            return OrderPaymentResult.Failed(OrderErrorCodes.NotFound);
        }

        if (!order.CanRecordPayment || order.CurrentQuotation is null)
        {
            return OrderPaymentResult.Failed(OrderErrorCodes.NotPayable);
        }

        order.RecordPayment(succeeded, payHerePaymentId, at);

        try
        {
            await shared.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // No row was updated (xmin changed), so the transaction is still usable; the caller rolls it back.
            return OrderPaymentResult.Failed(OrderErrorCodes.ConcurrentChange);
        }

        return OrderPaymentResult.Success();
    }

    public async Task<OrderInvoiceDetails?> GetInvoiceDetailsAsync(Guid orderId, CancellationToken cancellationToken = default)
    {
        // Quotation lines are owned, so they load with the quotations.
        var order = await db.Orders.AsNoTracking()
            .Include(o => o.Quotations)
            .SingleOrDefaultAsync(o => o.Id == orderId, cancellationToken);

        return order is null ? null : ToInvoiceDetails(order);
    }

    /// <summary>The order as its invoice shows it; null without an accepted quotation (nothing was paid for).</summary>
    internal static OrderInvoiceDetails? ToInvoiceDetails(TransportOrder order)
    {
        // The paid quotation is the accepted one; a later one can't exist once accepted, but take the newest to be safe.
        var accepted = order.Quotations
            .Where(q => q.Status == QuotationStatus.Accepted)
            .MaxBy(q => q.SentAt);
        if (accepted is null)
        {
            return null;
        }

        return new OrderInvoiceDetails(
            order.Id,
            order.OrderNumber,
            order.Customer.CompanyName,
            order.Customer.ContactName,
            order.Customer.ContactEmail,
            order.Pickup.Address,
            order.Pickup.City,
            order.Destination.Address,
            order.Destination.City,
            order.PickupAt,
            order.Cargo.Name ?? order.Cargo.Description,
            order.Cargo.WeightKg,
            accepted.QuotationNumber,
            accepted.Total,
            accepted.Lines
                .OrderBy(l => l.SortOrder)
                .Select(l => new OrderInvoiceLine(l.Label, l.Detail, l.Amount))
                .ToList());
    }

    internal static PayableOrder ToPayable(TransportOrder order)
    {
        // Only an accepted quotation is ever paid; the order's current one may also be sent, declined or expired.
        var accepted = order.CurrentQuotation is { Status: QuotationStatus.Accepted } quotation ? quotation : null;

        return new PayableOrder(
            order.Id,
            order.OrderNumber,
            JsonNamingPolicy.KebabCaseLower.ConvertName(order.Status.ToString()),
            JsonNamingPolicy.KebabCaseLower.ConvertName(order.PaymentStatus.ToString()),
            order.PaymentStatus == OrderPaymentStatus.Paid,
            order.CanRecordPayment && accepted is not null,
            accepted?.Total,
            Currency,
            accepted?.QuotationNumber,
            accepted?.ValidUntil,
            order.Pickup.Address,
            order.Pickup.City,
            order.Destination.City,
            order.Customer.ContactPhone);
    }
}
