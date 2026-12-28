using System.Text.Json;
using FleetSync.IntegrationTests.Auth;
using FleetSync.IntegrationTests.Orders;
using FleetSync.Modules.Fleet.Contracts;
using FleetSync.Modules.Fleet.Domain;
using FleetSync.Modules.Fleet.Infrastructure.Persistence;
using FleetSync.Modules.Orders.Infrastructure.Persistence;
using FleetSync.Modules.Trips.Contracts;
using FleetSync.Modules.Trips.Domain;
using FleetSync.Modules.Trips.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static FleetSync.IntegrationTests.Auth.StaffTestHelpers;

namespace FleetSync.IntegrationTests.Trips;

/// <summary>
/// ITripsForCustomers (Trips.Contracts) against PostgreSQL, with a real vehicle (Fleet) and a real driver (Auth), and the
/// customer's Order details that now show the trip.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class TripsForCustomersTests(AuthApiFactory factory)
{
    private static string UniquePlate() => $"T{Random.Shared.Next(100, 999)} CT-{Random.Shared.Next(1000, 9999)}";

    private async Task<(Guid VehicleId, string Plate, Guid DriverId, string DriverName)> VehicleAndDriverAsync()
    {
        var plate = UniquePlate();
        var vehicle = Vehicle.Register(plate, "Isuzu", "Forward", VehicleType.Heavy9t, 9, "Colombo depot", 50_000, null, DateTimeOffset.UtcNow);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var fleet = scope.ServiceProvider.GetRequiredService<FleetDbContext>();
            fleet.Vehicles.Add(vehicle);
            await fleet.SaveChangesAsync();
        }

        var name = $"Saman Driver {Guid.NewGuid().ToString("N")[..6]}";
        var driver = await CreateDriverAsync(factory, name: name);
        return (vehicle.Id, plate, driver, name);
    }

    private async Task SaveAsync(params Trip[] trips)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TripsDbContext>();
        foreach (var trip in trips)
        {
            db.Trips.Add(trip);
            await db.SaveChangesAsync();
        }
    }

    private async Task<CustomerTrip?> FindAsync(string orderNumber)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ITripsForCustomers>().FindForOrderAsync(orderNumber);
    }

    [Fact]
    public async Task DraftTrip_HasNoVehicleOrDriver()
    {
        var order = await TripsTestHelpers.CreateOrderAsync(factory);
        var draft = TripsTestHelpers.NewTrip(order);
        await SaveAsync(draft);

        var trip = await FindAsync(order.OrderNumber.ToLowerInvariant());

        Assert.NotNull(trip);
        Assert.Equal((draft.TripNumber, "draft"), (trip.TripNumber, trip.Status));
        Assert.Null(trip.VehiclePlate);
        Assert.Null(trip.DriverName);
        Assert.Equal(draft.PlannedStart, trip.PlannedStart, TimeSpan.FromMilliseconds(1));
        Assert.Equal(draft.PlannedEnd, trip.PlannedEnd, TimeSpan.FromMilliseconds(1));
    }

    [Fact]
    public async Task AssignedTrip_HasThePlateAndTheDriversName()
    {
        var (vehicleId, plate, driverId, driverName) = await VehicleAndDriverAsync();
        var order = await TripsTestHelpers.CreateOrderAsync(factory);
        var assigned = TripsTestHelpers.NewTrip(order);
        assigned.Assign(vehicleId, driverId, Guid.CreateVersion7(), TripsTestHelpers.Coordinator, null, DateTimeOffset.UtcNow);
        await SaveAsync(assigned);

        var trip = await FindAsync(order.OrderNumber);

        Assert.Equal(("assigned", plate, driverName), (trip!.Status, trip.VehiclePlate, trip.DriverName));
        Assert.Null(trip.StartedAt);
    }

    [Fact]
    public async Task TripInProgress_HasItsStepTimes()
    {
        var (vehicleId, plate, driverId, _) = await VehicleAndDriverAsync();
        var order = await TripsTestHelpers.CreateOrderAsync(factory);
        var started = TripsTestHelpers.NewTrip(order);
        var now = DateTimeOffset.UtcNow;
        started.Assign(vehicleId, driverId, Guid.CreateVersion7(), TripsTestHelpers.Coordinator, null, now);
        started.Start(driverId, 50_010, now.AddMinutes(1));
        started.RecordPickup(driverId, "Sunil (store keeper)", PickupCargoCondition.AllLoaded, null, now.AddMinutes(20));
        await SaveAsync(started);

        var trip = await FindAsync(order.OrderNumber);

        Assert.Equal(("in-progress", plate), (trip!.Status, trip.VehiclePlate));
        Assert.Equal(now.AddMinutes(1), trip.StartedAt!.Value, TimeSpan.FromMilliseconds(1));
        Assert.Equal(now.AddMinutes(20), trip.CargoPickedUpAt!.Value, TimeSpan.FromMilliseconds(1));
        Assert.Null(trip.CompletedAt);
    }

    [Fact]
    public async Task CancelledThenRecreated_TheNewTripIsCurrent()
    {
        var order = await TripsTestHelpers.CreateOrderAsync(factory);
        var cancelled = TripsTestHelpers.NewTrip(order).Assigned();
        cancelled.Cancel(TripsTestHelpers.Coordinator, "Wrong vehicle", DateTimeOffset.UtcNow);
        var recreated = TripsTestHelpers.NewTrip(order);
        await SaveAsync(cancelled, recreated);

        var trip = await FindAsync(order.OrderNumber);

        Assert.Equal((recreated.TripNumber, "draft"), (trip!.TripNumber, trip.Status));
    }

    [Fact]
    public async Task OnlyACancelledTrip_IsReturned_AndAnOrderWithoutATripIsNull()
    {
        var withTrip = await TripsTestHelpers.CreateOrderAsync(factory);
        var cancelled = TripsTestHelpers.NewTrip(withTrip).Assigned();
        cancelled.Cancel(TripsTestHelpers.Coordinator, "Customer closed the site", DateTimeOffset.UtcNow);
        await SaveAsync(cancelled);

        Assert.Equal("cancelled", (await FindAsync(withTrip.OrderNumber))?.Status);
        Assert.Null(await FindAsync("ORD-0000001"));
    }

    // ───────────── Customer Order details ─────────────

    [Fact]
    public async Task CustomerOrderDetails_IncludeTheTrip()
    {
        var (vehicleId, plate, driverId, driverName) = await VehicleAndDriverAsync();
        var customer = await CustomerTestHelpers.CreateCustomerAsync(factory);
        var number = await CustomerTestHelpers.CreateCompanyOrderAsync(factory, customer, quoted: true);
        var now = DateTimeOffset.UtcNow;

        Trip trip;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var orders = scope.ServiceProvider.GetRequiredService<OrdersDbContext>();
            var order = await orders.Orders.Include(o => o.Quotations).SingleAsync(o => o.OrderNumber == number);
            order.AcceptQuotation(now);
            order.RecordPayment(succeeded: true, reference: "PAY-T1", now.AddSeconds(1));
            trip = TripsTestHelpers.NewTrip(order);
            trip.Assign(vehicleId, driverId, Guid.CreateVersion7(), TripsTestHelpers.Coordinator, null, now.AddSeconds(2));
            order.ScheduleTrip(trip.Id, trip.TripNumber, TripsTestHelpers.Coordinator, now.AddSeconds(2));
            await orders.SaveChangesAsync();
        }
        await SaveAsync(trip);

        var body = JsonDocument.Parse(
            await CustomerTestHelpers.ClientFor(factory, customer).GetStringAsync($"/api/customer/orders/{number}")).RootElement;

        Assert.Equal(trip.TripNumber, body.GetProperty("tripNumber").GetString());
        var shown = body.GetProperty("trip");
        Assert.Equal(trip.TripNumber, shown.GetProperty("tripNumber").GetString());
        Assert.Equal("assigned", shown.GetProperty("status").GetString());
        Assert.Equal(plate, shown.GetProperty("vehiclePlate").GetString());
        Assert.Equal(driverName, shown.GetProperty("driverName").GetString());
        Assert.Equal(trip.PlannedStart, shown.GetProperty("plannedStart").GetDateTimeOffset(), TimeSpan.FromMilliseconds(1));
        Assert.Equal(trip.PlannedEnd, shown.GetProperty("plannedEnd").GetDateTimeOffset(), TimeSpan.FromMilliseconds(1));
        Assert.Equal(JsonValueKind.Null, shown.GetProperty("startedAt").ValueKind);
    }

    [Fact]
    public async Task CustomerOrderDetails_WithoutATrip_HaveNoTrip()
    {
        var customer = await CustomerTestHelpers.CreateCustomerAsync(factory);
        var number = await CustomerTestHelpers.CreateCompanyOrderAsync(factory, customer);

        var body = JsonDocument.Parse(
            await CustomerTestHelpers.ClientFor(factory, customer).GetStringAsync($"/api/customer/orders/{number}")).RootElement;

        Assert.Equal(JsonValueKind.Null, body.GetProperty("trip").ValueKind);
    }
}
