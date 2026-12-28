using System.Collections.Concurrent;
using FleetSync.IntegrationTests.Auth;
using FleetSync.IntegrationTests.Trips;
using FleetSync.Modules.Fleet.Contracts;
using FleetSync.Modules.Orders.Contracts;
using FleetSync.Modules.Orders.Domain;
using FleetSync.Modules.Orders.Infrastructure.Persistence;
using FleetSync.Modules.Trips.Contracts;
using FleetSync.Modules.Trips.Infrastructure.Persistence;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace FleetSync.IntegrationTests.Chat;

/// <summary>
/// The read contracts and the order event Chat needs to resolve rooms without its own copy (DI-45, issue #73), against
/// PostgreSQL: <see cref="IOrdersForChat"/>, <see cref="ITripsForChat"/> and <see cref="OrderStatusChanged"/>.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class ChatReadContractsTests(AuthApiFactory factory)
{
    // ── IOrdersForChat ────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task OrdersForChat_FindsTheOrderInAnyCase_WithTheReviewingCoordinatorAndRoute()
    {
        var order = await TripsTestHelpers.CreateOrderAsync(factory);
        await using var scope = factory.Services.CreateAsyncScope();
        var orders = scope.ServiceProvider.GetRequiredService<IOrdersForChat>();

        var facts = await orders.FindAsync($"  {order.OrderNumber.ToLowerInvariant()} ");

        Assert.NotNull(facts);
        Assert.Equal(order.Id, facts.OrderId);
        Assert.Equal(order.CustomerUserId, facts.CustomerUserId);
        Assert.Equal(order.Customer.CompanyName, facts.CompanyName);
        Assert.Equal(TripsTestHelpers.Coordinator, facts.ReviewedByUserId);
        Assert.Equal("Nugegoda", facts.PickupCity);
        Assert.Equal("Kurunegala", facts.DestinationCity);
        Assert.Equal("accepted", facts.Status);
        Assert.Null(await orders.FindAsync("ORD-NOPE"));
    }

    [Fact]
    public async Task OrdersForChat_ListsTheCustomersOrders_NewestFirst_WithNoCoordinatorBeforeReview()
    {
        var customer = Guid.CreateVersion7();
        var older = await SubmitAsync(customer, DateTimeOffset.UtcNow.AddHours(-2));
        var newer = await SubmitAsync(customer, DateTimeOffset.UtcNow.AddHours(-1));
        await SubmitAsync(Guid.CreateVersion7(), DateTimeOffset.UtcNow);
        await using var scope = factory.Services.CreateAsyncScope();

        var list = await scope.ServiceProvider.GetRequiredService<IOrdersForChat>().ListForCustomerAsync(customer);

        Assert.Equal([newer.OrderNumber, older.OrderNumber], list.Select(o => o.OrderNumber));
        Assert.All(list, o => Assert.Null(o.ReviewedByUserId));
        Assert.All(list, o => Assert.Equal("pending-review", o.Status));
    }

    // ── ITripsForChat ─────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task TripsForChat_FindByOrder_PrefersTheActiveTripOverACancelledOne()
    {
        var order = await TripsTestHelpers.CreateOrderAsync(factory);
        var driver = Guid.CreateVersion7();
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TripsDbContext>();
            var cancelled = TripsTestHelpers.NewTrip(order).Assigned();
            cancelled.Cancel(TripsTestHelpers.Coordinator, "Wrong vehicle", DateTimeOffset.UtcNow);
            db.Trips.Add(cancelled);
            await db.SaveChangesAsync();
            db.Trips.Add(TripsTestHelpers.NewTrip(order).Assigned(driver));
            await db.SaveChangesAsync();
        }

        await using var read = factory.Services.CreateAsyncScope();
        var trip = await read.ServiceProvider.GetRequiredService<ITripsForChat>().FindByOrderAsync(order.OrderNumber.ToLowerInvariant());

        Assert.NotNull(trip);
        Assert.Equal("assigned", trip.Status);
        Assert.Equal(order.Id, trip.OrderId);
        Assert.Equal(driver, trip.DriverUserId);
        Assert.Equal(TripsTestHelpers.Coordinator, trip.CoordinatorUserId);
    }

    [Fact]
    public async Task TripsForChat_FindByOrder_ReturnsACancelledTrip_WhenItIsTheOnlyOne_AndNullWithoutATrip()
    {
        var withTrip = await TripsTestHelpers.CreateOrderAsync(factory);
        var withoutTrip = await TripsTestHelpers.CreateOrderAsync(factory);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TripsDbContext>();
            var trip = TripsTestHelpers.NewTrip(withTrip).Assigned();
            trip.Cancel(TripsTestHelpers.Coordinator, "Customer closed the site", DateTimeOffset.UtcNow);
            db.Trips.Add(trip);
            await db.SaveChangesAsync();
        }

        await using var read = factory.Services.CreateAsyncScope();
        var trips = read.ServiceProvider.GetRequiredService<ITripsForChat>();

        Assert.Equal("cancelled", (await trips.FindByOrderAsync(withTrip.OrderNumber))?.Status);
        Assert.Null(await trips.FindByOrderAsync(withoutTrip.OrderNumber));
    }

    [Fact]
    public async Task TripsForChat_ListForUser_FollowsTheCurrentAssignment_AndItsCoordinator()
    {
        var order = await TripsTestHelpers.CreateOrderAsync(factory);
        var (firstDriver, secondDriver, mechanic) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        var otherCoordinator = Guid.CreateVersion7();
        string tripNumber;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TripsDbContext>();
            var trip = TripsTestHelpers.NewTrip(order).Assigned(firstDriver);
            // Another coordinator reassigns it: they become the room's coordinator, the first driver leaves.
            trip.Assign(Guid.CreateVersion7(), secondDriver, mechanic, otherCoordinator, "First driver is sick",
                DateTimeOffset.UtcNow.AddMinutes(5));
            db.Trips.Add(trip);
            await db.SaveChangesAsync();
            tripNumber = trip.TripNumber;
        }

        await using var read = factory.Services.CreateAsyncScope();
        var trips = read.ServiceProvider.GetRequiredService<ITripsForChat>();

        var forDriver = Assert.Single(await trips.ListForUserAsync(secondDriver));
        Assert.Equal(tripNumber, forDriver.TripNumber);
        Assert.Equal(otherCoordinator, forDriver.CoordinatorUserId);
        Assert.Equal(mechanic, forDriver.MechanicUserId);
        Assert.Equal(tripNumber, Assert.Single(await trips.ListForUserAsync(mechanic)).TripNumber);
        Assert.Equal(tripNumber, Assert.Single(await trips.ListForUserAsync(otherCoordinator)).TripNumber);
        Assert.Empty(await trips.ListForUserAsync(firstDriver));
        Assert.DoesNotContain(await trips.ListForUserAsync(TripsTestHelpers.Coordinator), t => t.TripNumber == tripNumber);
    }

    // ── OrderStatusChanged ────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task OrderStatusChanged_IsPublishedAfterEachSave_ThatChangesTheStatus()
    {
        var recorded = new ConcurrentQueue<OrderStatusChanged>();
        await using var host = WithRecorder(recorded);
        var customer = Guid.CreateVersion7();

        await using (var scope = host.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OrdersDbContext>();
            var order = NewOrder(customer, DateTimeOffset.UtcNow);
            db.Orders.Add(order);
            await db.SaveChangesAsync();

            order.SendQuotation($"QT-C{Random.Shared.Next(10_000_000, 99_999_999)}", VehicleType.Heavy9t, 96,
                [new QuotationLine(QuotationLineKind.Distance, "Distance charge", "96 km × LKR 210", 20160, 0)],
                DateTimeOffset.UtcNow.AddDays(1), null, TripsTestHelpers.Coordinator, DateTimeOffset.UtcNow);
            await db.SaveChangesAsync();

            order.RecordQuotationViewed(DateTimeOffset.UtcNow); // no status change, no event
            await db.SaveChangesAsync();
        }

        var events = recorded.Where(e => e.CustomerUserId == customer).ToList();
        Assert.Equal([(null, "pending-review"), ("pending-review", "quoted")],
            events.Select(e => (e.PreviousStatus, e.Status)));
    }

    [Fact]
    public async Task OrderStatusChanged_InAnExplicitTransaction_WaitsForTheCommit_AndIsDroppedOnRollback()
    {
        var recorded = new ConcurrentQueue<OrderStatusChanged>();
        await using var host = WithRecorder(recorded);
        var (committed, rolledBack) = (Guid.CreateVersion7(), Guid.CreateVersion7());

        await using (var scope = host.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OrdersDbContext>();
            await using (var transaction = await db.Database.BeginTransactionAsync())
            {
                db.Orders.Add(NewOrder(committed, DateTimeOffset.UtcNow));
                await db.SaveChangesAsync();
                Assert.DoesNotContain(recorded, e => e.CustomerUserId == committed);
                await transaction.CommitAsync();
            }

            await using (var transaction = await db.Database.BeginTransactionAsync())
            {
                db.Orders.Add(NewOrder(rolledBack, DateTimeOffset.UtcNow));
                await db.SaveChangesAsync();
                await transaction.RollbackAsync();
            }
        }

        Assert.Single(recorded, e => e.CustomerUserId == committed);
        Assert.DoesNotContain(recorded, e => e.CustomerUserId == rolledBack);
    }

    [Fact]
    public async Task OrderStatusChanged_IsNotPublished_ForChangesSavedInTheTripsTransaction()
    {
        var recorded = new ConcurrentQueue<OrderStatusChanged>();
        await using var host = WithRecorder(recorded);
        var order = await TripsTestHelpers.CreateOrderAsync(factory);

        await using (var scope = host.Services.CreateAsyncScope())
        {
            // How Trips schedules an order: its own transaction, shared with Orders (announced by TripAssigned instead).
            var trips = scope.ServiceProvider.GetRequiredService<TripsDbContext>();
            await using var transaction = await trips.Database.BeginTransactionAsync();
            var result = await scope.ServiceProvider.GetRequiredService<IOrdersForTrips>().MarkTripScheduledAsync(
                order.Id, Guid.CreateVersion7(), "TRP-C1", TripsTestHelpers.Coordinator, transaction.GetDbTransaction());
            Assert.True(result.Succeeded);
            await transaction.CommitAsync();
        }

        Assert.DoesNotContain(recorded, e => e.OrderId == order.Id);
    }

    // ── Helpers ───────────────────────────────────────────────────────────────────────────────

    private Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> WithRecorder(ConcurrentQueue<OrderStatusChanged> recorded) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddScoped<IOrderEventHandler<OrderStatusChanged>>(_ => new Recorder(recorded))));

    private sealed class Recorder(ConcurrentQueue<OrderStatusChanged> recorded) : IOrderEventHandler<OrderStatusChanged>
    {
        public Task HandleAsync(OrderStatusChanged orderEvent, CancellationToken cancellationToken)
        {
            recorded.Enqueue(orderEvent);
            return Task.CompletedTask;
        }
    }

    private async Task<TransportOrder> SubmitAsync(Guid customer, DateTimeOffset at)
    {
        var order = NewOrder(customer, at);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OrdersDbContext>();
        db.Orders.Add(order);
        await db.SaveChangesAsync();
        return order;
    }

    private static TransportOrder NewOrder(Guid customer, DateTimeOffset at) =>
        TransportOrder.Submit(
            $"ORD-C{Random.Shared.Next(10_000_000, 99_999_999)}",
            customer,
            customerCompanyId: null,
            new CustomerSnapshot("Lanka Tiles", "Dilini Perera", "077 214 5590", "orders@lankatiles.lk"),
            new Location("No. 215, Nawala Road", "Nugegoda"),
            new Location("Kurunegala Distribution Yard", "Kurunegala"),
            at.AddDays(2),
            at.AddDays(2).AddHours(5),
            new CargoDetails(CargoType.Pallets, "Ceramic tiles", 6200, 12),
            VehicleType.Heavy9t,
            at);
}
