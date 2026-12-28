using FleetSync.Modules.Trips.Application.CoordinatorTrips;
using FleetSync.Modules.Trips.Domain;

namespace FleetSync.Modules.Trips.UnitTests;

/// <summary>The small rules behind the Trips list and details.</summary>
public sealed class TripQueryRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 6, 0, 0, TimeSpan.Zero);

    [Fact]
    public void EventsAtTheSameInstant_AreListedNewestStepFirst()
    {
        var trip = TestData.Draft();
        trip.Reschedule(trip.PlannedStart.AddHours(1), trip.PlannedEnd.AddHours(1), TestData.Coordinator, Now);
        trip.Assign(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), TestData.Coordinator, null, Now);

        var ordered = trip.Events
            .OrderByDescending(e => e.OccurredAt)
            .ThenByDescending(e => TripQueryService.LifecycleRank(e.Type))
            .Select(e => e.Type)
            .ToList();

        Assert.Equal(TripEventType.Assigned, ordered[0]);
        Assert.Equal(TripEventType.Rescheduled, ordered[1]);
    }

    [Fact]
    public void EveryEventType_HasItsOwnRank() =>
        Assert.Equal(
            Enum.GetValues<TripEventType>().Length,
            Enum.GetValues<TripEventType>().Select(TripQueryService.LifecycleRank).Distinct().Count());

    [Fact]
    public void AnAssignedTripPastItsStart_IsNotStartedOnTime()
    {
        var trip = TestData.Draft();
        trip.Assign(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), TestData.Coordinator, null, Now);

        Assert.True(TripQueryService.NotStartedOnTime(trip, trip.PlannedStart.AddMinutes(1)));
        Assert.False(TripQueryService.NotStartedOnTime(trip, trip.PlannedStart.AddMinutes(-1)));
    }

    [Fact]
    public void ADeliveredTrip_IsMissingItsEndOdometer_UntilCompleted()
    {
        var driver = Guid.NewGuid();
        var trip = TestData.Draft();
        trip.Assign(Guid.NewGuid(), driver, Guid.NewGuid(), TestData.Coordinator, null, Now);
        trip.Start(driver, 1000, Now);
        trip.RecordPickup(driver, "Dilini", PickupCargoCondition.AllLoaded, null, Now);
        Assert.False(TripQueryService.EndOdometerMissing(trip));

        trip.RecordDelivery(driver, Now);
        Assert.True(TripQueryService.EndOdometerMissing(trip));

        trip.Complete(driver, 1100, Now);
        Assert.False(TripQueryService.EndOdometerMissing(trip));
    }

    [Theory]
    [InlineData(" trp-2301 ", "TRP-2301")]
    [InlineData("TRP-2301", "TRP-2301")]
    public void TripNumbers_AreMatchedWhateverTheCase(string typed, string expected) =>
        Assert.Equal(expected, TripQueryService.NormalizeNumber(typed));
}
