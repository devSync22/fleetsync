using FleetSync.IntegrationTests.Auth;
using FleetSync.Modules.Trips.Domain;
using FleetSync.Modules.Trips.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static FleetSync.IntegrationTests.Trips.TripsTestHelpers;

namespace FleetSync.IntegrationTests.Trips;

/// <summary>The trips tables against PostgreSQL: saving, history rows, one trip per order, numbers and concurrency.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class TripsPersistenceTests(AuthApiFactory factory)
{
    private async Task SaveAsync(Trip trip)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TripsDbContext>();
        db.Trips.Add(trip);
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task ATrip_IsSavedWithItsCopiedOrder_AssignmentAndHistory()
    {
        var order = await CreateOrderAsync(factory);
        var trip = NewTrip(order).Assigned();
        await SaveAsync(trip);

        await using var scope = factory.Services.CreateAsyncScope();
        var saved = await scope.ServiceProvider.GetRequiredService<TripsDbContext>().Trips.AsNoTracking()
            .Include(t => t.Assignments)
            .Include(t => t.Events)
            .SingleAsync(t => t.Id == trip.Id);

        Assert.Equal(TripStatus.Assigned, saved.Status);
        Assert.Equal(order.OrderNumber, saved.OrderNumber);
        Assert.Equal("Nugegoda", saved.Pickup.City);
        Assert.Equal("Ceramic tiles", saved.Cargo.Description);
        // Both stored (PostgreSQL keeps microseconds, .NET ticks are finer), so compare stored with stored.
        Assert.Equal(saved.DeliverBy, saved.PlannedEnd);
        Assert.NotNull(saved.DeliverBy);
        Assert.Single(saved.Assignments);
        Assert.Equal([TripEventType.Created, TripEventType.Assigned], saved.Events.OrderBy(e => e.OccurredAt).Select(e => e.Type));
    }

    [Fact]
    public async Task Reassigning_ALoadedTrip_InsertsTheNewAssignment_AndClosesTheOldOne()
    {
        // Keys are set by the domain, so EF must INSERT the new rows instead of treating them as existing ones.
        var trip = NewTrip(await CreateOrderAsync(factory)).Assigned();
        await SaveAsync(trip);
        var newDriver = Guid.CreateVersion7();

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TripsDbContext>();
            var loaded = await db.Trips.Include(t => t.Assignments).SingleAsync(t => t.Id == trip.Id);
            loaded.Assign(loaded.VehicleId!.Value, newDriver, loaded.MechanicUserId!.Value, Coordinator, "Driver on leave",
                DateTimeOffset.UtcNow);
            await db.SaveChangesAsync();
        }

        await using var check = factory.Services.CreateAsyncScope();
        var assignments = await check.ServiceProvider.GetRequiredService<TripsDbContext>().TripAssignments.AsNoTracking()
            .Where(a => a.TripId == trip.Id)
            .OrderBy(a => a.AssignedAt)
            .ToListAsync();
        Assert.Equal(2, assignments.Count);
        Assert.NotNull(assignments[0].EndedAt);
        Assert.Null(assignments[1].EndedAt);
        Assert.Equal(newDriver, assignments[1].DriverUserId);
        Assert.Equal("Driver on leave", assignments[1].Reason);
    }

    [Fact]
    public async Task AnOrder_CanHaveOnlyOneTripThatIsNotCancelled()
    {
        var order = await CreateOrderAsync(factory);
        var first = NewTrip(order);
        await SaveAsync(first);

        await Assert.ThrowsAsync<DbUpdateException>(() => SaveAsync(NewTrip(order)));

        // Once the first trip is cancelled, the order may get a new one.
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TripsDbContext>();
            var loaded = await db.Trips.SingleAsync(t => t.Id == first.Id);
            loaded.Cancel(Coordinator, "Wrong date", DateTimeOffset.UtcNow);
            await db.SaveChangesAsync();
        }

        await SaveAsync(NewTrip(order));
    }

    [Fact]
    public async Task TripNumbers_ComeFromTheSequence_StartingAt2300()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var numbers = scope.ServiceProvider.GetRequiredService<ITripNumbers>();

        var first = await numbers.NextAsync(CancellationToken.None);
        var second = await numbers.NextAsync(CancellationToken.None);

        Assert.StartsWith("TRP-", first);
        Assert.True(long.Parse(first[4..]) >= 2300);
        Assert.Equal(long.Parse(first[4..]) + 1, long.Parse(second[4..]));
    }

    [Fact]
    public async Task CancelAndPickupAtTheSameMoment_OnlyOneWins()
    {
        // Driver plan §5: the coordinator cancels while the driver records the pickup. xmin lets exactly one save.
        var driver = Guid.CreateVersion7();
        var trip = NewTrip(await CreateOrderAsync(factory)).Assigned(driver);
        trip.Start(driver, 174_330, DateTimeOffset.UtcNow);
        await SaveAsync(trip);

        await using var coordinatorScope = factory.Services.CreateAsyncScope();
        await using var driverScope = factory.Services.CreateAsyncScope();
        var coordinatorDb = coordinatorScope.ServiceProvider.GetRequiredService<TripsDbContext>();
        var driverDb = driverScope.ServiceProvider.GetRequiredService<TripsDbContext>();
        var asCoordinator = await coordinatorDb.Trips.SingleAsync(t => t.Id == trip.Id);
        var asDriver = await driverDb.Trips.SingleAsync(t => t.Id == trip.Id);

        asDriver.RecordPickup(driver, "Sunil (stores)", PickupCargoCondition.AllLoaded, null, DateTimeOffset.UtcNow);
        asCoordinator.Cancel(Coordinator, "Customer's site closed", DateTimeOffset.UtcNow);

        await driverDb.SaveChangesAsync();
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => coordinatorDb.SaveChangesAsync());
    }
}
