using FleetSync.Modules.Orders.Application.ForPayments;
using FleetSync.Modules.Orders.Contracts;
using FleetSync.Modules.Orders.Domain;
using static FleetSync.Modules.Orders.UnitTests.TestData;

namespace FleetSync.Modules.Orders.UnitTests;

/// <summary>
/// What Orders hands to Payments (payments-module-plan.md §6.1): the invoice details copied when an invoice is issued,
/// and the payable facts checkout reads.
/// </summary>
public sealed class OrdersForPaymentsTests
{
    private static readonly DateTimeOffset Open = Now.AddHours(2);

    [Fact]
    public void Invoice_details_copy_the_customer_route_cargo_and_accepted_quotation()
    {
        var order = QuotedOrder();
        order.AcceptQuotation(Open);

        var details = OrdersForPayments.ToInvoiceDetails(order);

        Assert.NotNull(details);
        Assert.Equal((order.Id, "ORD-1049"), (details.OrderId, details.OrderNumber));

        // Customer
        Assert.Equal(("Lanka Tiles PLC", "Dilini Perera", "orders@lankatiles.lk"),
            (details.CustomerCompanyName, details.ContactName, details.ContactEmail));

        // Route
        Assert.Equal(("No. 215, Nawala Road", "Nugegoda"), (details.PickupAddress, details.PickupCity));
        Assert.Equal(("Kurunegala Distribution Yard", "Kurunegala"), (details.DestinationAddress, details.DestinationCity));
        Assert.Equal(Now.AddDays(2), details.PickupAt);

        // Cargo: its name ("Ceramic tiles") and weight
        Assert.Equal(("Ceramic tiles", 6200m), (details.CargoType, details.CargoWeightKg));

        // Accepted quotation: number, total and its lines in order, adding up to the total
        Assert.Equal("QT-2026-0001", details.QuotationNumber);
        Assert.Equal(27660m, details.QuotationTotal);
        Assert.Equal(
            [
                new OrderInvoiceLine("Distance charge", "96 km × LKR 210", 20160m),
                new OrderInvoiceLine("Load charge", "6.2 t", 4500m),
                new OrderInvoiceLine("Loading and unloading", "12 pallets", 3000m),
            ],
            details.Lines);
        Assert.Equal(details.QuotationTotal, details.Lines.Sum(l => l.Amount));
    }

    [Fact]
    public void An_order_without_an_accepted_quotation_has_no_invoice_details()
    {
        Assert.Null(OrdersForPayments.ToInvoiceDetails(NewOrder()));
        Assert.Null(OrdersForPayments.ToInvoiceDetails(QuotedOrder()));
    }

    [Fact]
    public void Payable_is_paid_only_once_the_payment_is_recorded()
    {
        var order = QuotedOrder();
        order.AcceptQuotation(Open);

        var before = OrdersForPayments.ToPayable(order);
        Assert.Equal((false, true, "awaiting-payment"), (before.IsPaid, before.IsPayable, before.PaymentStatus));

        order.RecordPayment(succeeded: true, "320025071278", Open.AddMinutes(5));

        var after = OrdersForPayments.ToPayable(order);
        Assert.Equal((true, false, "paid"), (after.IsPaid, after.IsPayable, after.PaymentStatus));
    }

    [Fact]
    public void A_failed_payment_is_not_paid_and_can_be_tried_again()
    {
        var order = QuotedOrder();
        order.AcceptQuotation(Open);
        order.RecordPayment(succeeded: false, null, Open.AddMinutes(5));

        var payable = OrdersForPayments.ToPayable(order);

        Assert.Equal((false, true, "payment-failed"), (payable.IsPaid, payable.IsPayable, payable.PaymentStatus));
    }
}
