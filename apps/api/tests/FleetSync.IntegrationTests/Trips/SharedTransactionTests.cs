using FleetSync.IntegrationTests.Auth;
using FleetSync.Modules.Fleet.Contracts;
using FleetSync.Modules.Fleet.Infrastructure.Persistence;
using FleetSync.Modules.Orders.Contracts;
using FleetSync.Modules.Orders.Domain;
using FleetSync.Modules.Orders.Infrastructure.Persistence;
using FleetSync.Modules.Trips.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static FleetSync.IntegrationTests.Trips.TripsTestHelpers;
using FleetVehicle = FleetSync.Modules.Fleet.Domain.Vehicle;

namespace FleetSync.IntegrationTests.Trips;

/// <summary>
/// Orders.Contracts and the shared transaction (trips-availability-plan.md §6): a trip and its order — and an odometer
/// reading — commit together or not at all.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class SharedTransactionTests(AuthApiFactory factory)
{
    private async Task<TransportOrder> ReloadOrderAsync(Guid orderId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<OrdersDbContext>().Orders.AsNoTracking()
            .Include(o => o.Events)
            .SingleAsync(o => o.Id == orderId);
    }

    private async Task<bool> TripExistsAsync(Guid tripId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<TripsDbContext>().Trips.AnyAsync(t => t.Id == tripId);
    }

    /// <summary>Saves the trip and schedules its order in one transaction, as Create trip will (slice 2).</summary>
    private async Task<OrderTripResult> CreateAndScheduleAsync(Modules.Trips.Domain.Trip trip, Guid orderId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TripsDbContext>();
        var orders = scope.ServiceProvider.GetRequiredService<IOrdersForTrips>();
        var transactions = scope.ServiceProvider.GetRequiredService<TripTransactions>();

        return await transactions.RunAsync(
            async transaction =>
            {
                db.Trips.Add(trip);
                await db.SaveChangesAsync();
                return await orders.MarkTripScheduledAsync(orderId, trip.Id, trip.TripNumber, Coordinator, transaction);
            },
            result => result.Succeeded,
            CancellationToken.None);
    }

    [Fact]
    public async Task ReadyOrders_ListPaidOrders_WithWhatTheTripCopies()
    {
        var paid = await CreateOrderAsync(factory);
        var quotedOnly = await CreateOrderAsync(factory, paid: false);

        await using var scope = factory.Services.CreateAsyncScope();
        var orders = scope.ServiceProvider.GetRequiredService<IOrdersForTrips>();
        var ready = await orders.GetTripReadyOrdersAsync();
        var byNumber = await orders.GetTripReadyOrderAsync(paid.OrderNumber.ToLowerInvariant());

        var item = Assert.Single(ready, o => o.OrderId == paid.Id);
        Assert.DoesNotContain(ready, o => o.OrderId == quotedOnly.Id);
        Assert.Equal(VehicleType.Heavy9t, item.VehicleType);
        Assert.Equal(20160m, item.QuotedTotal);
        Assert.Equal("pallets", item.Cargo.Type);
        Assert.Equal(96, item.DistanceKm);
        Assert.Equal("Nugegoda", item.Pickup.City);
        Assert.Equal(paid.Id, byNumber?.OrderId);
        Assert.Null(await orders.GetTripReadyOrderAsync(quotedOnly.OrderNumber));
    }

    [Fact]
    public async Task CreateAndSchedule_CommitsTheTripAndTheOrderTogether()
    {
        var order = await CreateOrderAsync(factory);
        var trip = NewTrip(order).Assigned();

        var result = await CreateAndScheduleAsync(trip, order.Id);

        Assert.True(result.Succeeded);
        Assert.True(await TripExistsAsync(trip.Id));
        var saved = await ReloadOrderAsync(order.Id);
        Assert.Equal(OrderStatus.TripScheduled, saved.Status);
        Assert.Equal(trip.TripNumber, saved.TripNumber);
        Assert.Equal(trip.Id, saved.TripId);

        // Scheduled orders are no longer offered for a new trip.
        await using var scope = factory.Services.CreateAsyncScope();
        Assert.Null(await scope.ServiceProvider.GetRequiredService<IOrdersForTrips>().GetTripReadyOrderAsync(order.OrderNumber));
    }

    [Fact]
    public async Task WhenTheOrderRefuses_TheTripIsRolledBackToo()
    {
        var unpaid = await CreateOrderAsync(factory, paid: false);
        var trip = NewTrip(unpaid).Assigned();

        var result = await CreateAndScheduleAsync(trip, unpaid.Id);

        Assert.False(result.Succeeded);
        Assert.Equal(OrderErrorCodes.InvalidTransition, result.ErrorCode);
        Assert.False(await TripExistsAsync(trip.Id));
        Assert.Equal(OrderStatus.Quoted, (await ReloadOrderAsync(unpaid.Id)).Status);
    }

    [Fact]
    public async Task UnknownOrder_IsReported_AndNothingIsSaved()
    {
        var trip = NewTrip(await CreateOrderAsync(factory)).Assigned();

        var result = await CreateAndScheduleAsync(trip, Guid.NewGuid());

        Assert.Equal(OrderErrorCodes.NotFound, result.ErrorCode);
        Assert.False(await TripExistsAsync(trip.Id));
    }

    [Fact]
    public async Task WhenTheWorkThrows_NothingIsSaved()
    {
        var order = await CreateOrderAsync(factory);
        var trip = NewTrip(order).Assigned();

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TripsDbContext>();
            var orders = scope.ServiceProvider.GetRequiredService<IOrdersForTrips>();
            var transactions = scope.ServiceProvider.GetRequiredService<TripTransactions>();

            await Assert.ThrowsAsync<InvalidOperationException>(() => transactions.RunAsync<bool>(
                async transaction =>
                {
                    db.Trips.Add(trip);
                    await db.SaveChangesAsync();
                    await orders.MarkTripScheduledAsync(order.Id, trip.Id, trip.TripNumber, Coordinator, transaction);
                    throw new InvalidOperationException("Something failed after both changes.");
                },
                _ => true,
                CancellationToken.None));
        }

        Assert.False(await TripExistsAsync(trip.Id));
        Assert.Equal(OrderStatus.Accepted, (await ReloadOrderAsync(order.Id)).Status);
    }

    [Fact]
    public async Task DriverStepsAndCancel_MoveTheOrder_AndAPaidCancelledOrderAwaitsItsRefund()
    {
        var order = await CreateOrderAsync(factory);
        var trip = NewTrip(order).Assigned();
        Assert.True((await CreateAndScheduleAsync(trip, order.Id)).Succeeded);

        await using var scope = factory.Services.CreateAsyncScope();
        var orders = scope.ServiceProvider.GetRequiredService<IOrdersForTrips>();
        var transactions = scope.ServiceProvider.GetRequiredService<TripTransactions>();

        var started = await transactions.RunAsync(
            tx => orders.MarkInProgressAsync(order.Id, trip.DriverUserId!.Value, tx), r => r.Succeeded, CancellationToken.None);
        var cancelled = await transactions.RunAsync(
            tx => orders.MarkCancelledAsync(order.Id, "Customer's site closed", Coordinator, tx), r => r.Succeeded,
            CancellationToken.None);

        Assert.True(started.Succeeded);
        Assert.True(cancelled.Succeeded);
        Assert.True(cancelled.AwaitsRefund);

        var saved = await ReloadOrderAsync(order.Id);
        Assert.Equal(OrderStatus.Cancelled, saved.Status);
        Assert.Equal(OrderPaymentStatus.Paid, saved.PaymentStatus);
        Assert.Contains(saved.Events, e => e.Type == OrderEventType.RefundPending);
    }

    [Fact]
    public async Task CompletingAnOrderThatIsNotInProgress_IsAnInvalidTransition()
    {
        var order = await CreateOrderAsync(factory);

        await using var scope = factory.Services.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<TripTransactions>().RunAsync(
            tx => scope.ServiceProvider.GetRequiredService<IOrdersForTrips>()
                .MarkCompletedAsync(order.Id, Guid.CreateVersion7(), tx),
            r => r.Succeeded,
            CancellationToken.None);

        Assert.Equal(OrderErrorCodes.InvalidTransition, result.ErrorCode);
    }

    [Fact]
    public async Task AnOdometerReading_RollsBackWithTheTripTransaction()
    {
        var vehicle = FleetVehicle.Register(
            $"T{Random.Shared.Next(100, 999)} LT-{Random.Shared.Next(1000, 9999)}", "Isuzu", "Forward",
            VehicleType.Heavy14t, 12, "Colombo depot", 50_000, null, DateTimeOffset.UtcNow);
        await using (var setup = factory.Services.CreateAsyncScope())
        {
            var fleet = setup.ServiceProvider.GetRequiredService<FleetDbContext>();
            fleet.Vehicles.Add(vehicle);
            await fleet.SaveChangesAsync();
        }

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var recorder = scope.ServiceProvider.GetRequiredService<IOdometerRecorder>();
            var transactions = scope.ServiceProvider.GetRequiredService<TripTransactions>();

            // Recorded inside the transaction, but something else in the step fails: nothing may stay.
            var result = await transactions.RunAsync(
                tx => recorder.RecordOdometerReadingAsync(
                    new RecordOdometerReading(vehicle.Id, 50_120, OdometerSource.TripStart, Guid.CreateVersion7()), tx),
                _ => false,
                CancellationToken.None);
            Assert.True(result.Succeeded);
        }

        await using var check = factory.Services.CreateAsyncScope();
        var directory = check.ServiceProvider.GetRequiredService<IVehicleDirectory>();
        Assert.Equal(50_000, (await directory.FindVehicleAsync(vehicle.Id))?.CurrentOdometerKm);
    }
}
