using FleetSync.IntegrationTests.Auth;
using FleetSync.Modules.Fleet.Contracts;
using FleetSync.Modules.Orders.Domain;
using FleetSync.Modules.Orders.Infrastructure.Persistence;
using FleetSync.Modules.Trips.Domain;
using Microsoft.Extensions.DependencyInjection;

namespace FleetSync.IntegrationTests.Trips;

/// <summary>Shared steps for the Trips tests: orders in the state a trip needs, and trips built from them.</summary>
internal static class TripsTestHelpers
{
    public static readonly Guid Coordinator = Guid.CreateVersion7();

    /// <summary>
    /// Saves an order through the domain and returns it; <paramref name="paid"/> takes it to accepted and paid.
    /// <paramref name="customerUserId"/> is the customer who placed it (a made-up id when left out).
    /// </summary>
    public static async Task<TransportOrder> CreateOrderAsync(AuthApiFactory factory, bool paid = true, Guid? customerUserId = null)
    {
        var now = DateTimeOffset.UtcNow;
        var order = TransportOrder.Submit(
            $"ORD-T{Random.Shared.Next(10_000_000, 99_999_999)}",
            customerUserId ?? Guid.CreateVersion7(),
            customerCompanyId: null,
            new CustomerSnapshot($"TripCo{Guid.NewGuid():N}"[..20], "Dilini Perera", "077 214 5590", "orders@lankatiles.lk"),
            new Location("No. 215, Nawala Road", "Nugegoda", "Dilini Perera", "077 214 5590"),
            new Location("Kurunegala Distribution Yard", "Kurunegala"),
            now.AddDays(2),
            now.AddDays(2).AddHours(5),
            new CargoDetails(CargoType.Pallets, "Ceramic tiles", 6200, 12),
            VehicleType.Heavy9t,
            now.AddMinutes(-30));

        order.SendQuotation(
            $"QT-T{Random.Shared.Next(10_000_000, 99_999_999)}",
            VehicleType.Heavy9t,
            96,
            [new QuotationLine(QuotationLineKind.Distance, "Distance charge", "96 km × LKR 210", 20160, 0)],
            now.AddDays(1),
            null,
            Coordinator,
            now.AddMinutes(-20));

        if (paid)
        {
            order.AcceptQuotation(now.AddMinutes(-10));
            order.RecordPayment(succeeded: true, reference: "PAY-T1", now.AddMinutes(-9));
        }

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OrdersDbContext>();
        db.Orders.Add(order);
        await db.SaveChangesAsync();
        return order;
    }

    /// <summary>A draft trip for the order (not saved).</summary>
    public static Trip NewTrip(TransportOrder order, string? tripNumber = null)
    {
        var tripOrder = new TripOrder(
            order.Id,
            order.OrderNumber,
            order.Customer.CompanyName,
            new TripStop(order.Pickup.Address, order.Pickup.City, order.Pickup.ContactName, order.Pickup.ContactPhone),
            new TripStop(order.Destination.Address, order.Destination.City),
            order.PickupAt,
            order.DeliverBy,
            new TripCargo("pallets", order.Cargo.Description, order.Cargo.WeightKg, order.Cargo.UnitsCount),
            order.DistanceKm,
            VehicleType.Heavy9t);

        var (start, end) = Trip.DefaultWindow(order.PickupAt, order.DeliverBy);
        return Trip.Create(
            tripNumber ?? $"TRP-T{Random.Shared.Next(10_000_000, 99_999_999)}",
            tripOrder, start, end, Coordinator, null, DateTimeOffset.UtcNow);
    }

    /// <summary>Assigns made-up people and vehicle (Trips stores only their ids).</summary>
    public static Trip Assigned(this Trip trip, Guid? driver = null)
    {
        trip.Assign(Guid.CreateVersion7(), driver ?? Guid.CreateVersion7(), Guid.CreateVersion7(), Coordinator, null,
            DateTimeOffset.UtcNow);
        return trip;
    }
}
