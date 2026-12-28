using FleetSync.Modules.Trips.Application;
using FleetSync.Modules.Trips.Contracts;
using FleetSync.Modules.Trips.Domain;
using FleetSync.Modules.Trips.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace FleetSync.Modules.Trips.UnitTests;

public sealed class ModuleSetupTests
{
    private static TripsDbContext NewContext()
    {
        // Builds the model only; nothing connects to this database.
        var options = new DbContextOptionsBuilder<TripsDbContext>();
        TripsDbContextOptions.Configure(options, "Host=localhost;Database=unused");
        return new TripsDbContext(options.Options);
    }

    [Fact]
    public void Tables_LiveInTheTripsSchema()
    {
        using var context = NewContext();

        Assert.Equal("trips", context.Model.GetDefaultSchema());
    }

    [Theory]
    [InlineData("auth")]
    [InlineData("storage")]
    [InlineData("realtime")]
    [InlineData("extensions")]
    [InlineData("public")]
    public void Schema_IsNotReservedBySupabaseOrShared(string reserved) =>
        Assert.NotEqual(TripsDbContext.Schema, reserved);

    [Fact]
    public void Keys_AreNeverGeneratedByTheDatabase()
    {
        using var context = NewContext();

        // An assignment or event added to a loaded trip must be INSERTed, not UPDATEd (same rule as Orders).
        foreach (var entity in context.Model.GetEntityTypes().Where(e => !e.IsOwned()))
        {
            var key = Assert.Single(entity.FindPrimaryKey()!.Properties);
            Assert.Equal(ValueGenerated.Never, key.ValueGenerated);
        }
    }

    [Fact]
    public void OneOrder_HasAtMostOneTripThatIsNotCancelled()
    {
        using var context = NewContext();
        var index = context.Model.FindEntityType(typeof(Trip))!.GetIndexes()
            .Single(i => i.GetDatabaseName() == "IX_Trips_OrderId_NotCancelled");

        Assert.True(index.IsUnique);
        Assert.Equal("\"Status\" <> 'Cancelled'", index.GetFilter());
        // The filter compares with the stored text, so the enum must be stored by name.
        Assert.Equal(nameof(TripStatus.Cancelled), TripStatus.Cancelled.ToString());
    }

    [Fact]
    public void Stage_IsNotStored()
    {
        using var context = NewContext();

        Assert.Null(context.Model.FindEntityType(typeof(Trip))!.FindProperty(nameof(Trip.Stage)));
    }

    [Fact]
    public void TripNumbers_LookLikeTheMocks() => Assert.Equal("TRP-2300", TripNumbers.Format(2300));

    [Fact]
    public async Task Publisher_KeepsGoing_WhenAHandlerFails()
    {
        var services = new ServiceCollection();
        var second = new RecordingHandler();
        services.AddSingleton<ITripEventHandler<TripCancelled>>(new FailingHandler());
        services.AddSingleton<ITripEventHandler<TripCancelled>>(second);
        await using var provider = services.BuildServiceProvider();
        var publisher = new TripEventPublisher(provider, NullLogger<TripEventPublisher>.Instance);

        var cancelled = new TripCancelled(
            Guid.NewGuid(), "TRP-2300", Guid.NewGuid(), "ORD-1053", null, null, Guid.NewGuid(),
            "Customer's site closed", AwaitsRefund: true, DateTimeOffset.UtcNow);
        await publisher.PublishAsync(cancelled, CancellationToken.None);

        Assert.Same(cancelled, second.Received);
    }

    private sealed class FailingHandler : ITripEventHandler<TripCancelled>
    {
        public Task HandleAsync(TripCancelled tripEvent, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Push service is down.");
    }

    private sealed class RecordingHandler : ITripEventHandler<TripCancelled>
    {
        public TripCancelled? Received { get; private set; }

        public Task HandleAsync(TripCancelled tripEvent, CancellationToken cancellationToken)
        {
            Received = tripEvent;
            return Task.CompletedTask;
        }
    }
}
