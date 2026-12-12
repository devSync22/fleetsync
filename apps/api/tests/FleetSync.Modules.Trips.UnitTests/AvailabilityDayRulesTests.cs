using FleetSync.Modules.Trips.Application.Availability;
using FleetSync.Modules.Trips.Domain;

namespace FleetSync.Modules.Trips.UnitTests;

/// <summary>The pure rules behind GET /api/availability/day: trip windows, clipping to the day, mechanic load, initials.</summary>
public sealed class AvailabilityDayRulesTests
{
    // 3 Nov 2026 in Sri Lanka (UTC+05:30) runs from 2 Nov 18:30 UTC to 3 Nov 18:30 UTC.
    private static readonly DateTimeOffset DayStart = new(2026, 11, 2, 18, 30, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset DayEnd = DayStart.AddDays(1);
    private static readonly DateTimeOffset PlannedStart = DayStart.AddHours(9);
    private static readonly DateTimeOffset PlannedEnd = DayStart.AddHours(13);

    [Fact]
    public void AnAssignedTrip_HoldsItsPlannedWindow()
    {
        var window = AvailabilityDayService.Window(TripStatus.Assigned, PlannedStart, PlannedEnd, null, null, DayStart);

        Assert.Equal((PlannedStart, PlannedEnd), window);
    }

    [Fact]
    public void AnInProgressTrip_StartsWhenStarted_AndRunningLateHoldsUntilNow()
    {
        var startedAt = PlannedStart.AddMinutes(20);
        var now = PlannedEnd.AddHours(2);

        var window = AvailabilityDayService.Window(TripStatus.InProgress, PlannedStart, PlannedEnd, startedAt, null, now);

        Assert.Equal((startedAt, now), window);
    }

    [Fact]
    public void AnInProgressTrip_OnTime_KeepsItsPlannedEnd()
    {
        var window = AvailabilityDayService.Window(
            TripStatus.InProgress, PlannedStart, PlannedEnd, PlannedStart, null, PlannedStart.AddHours(1));

        Assert.Equal(PlannedEnd, window.End);
    }

    [Fact]
    public void ACompletedTrip_EndsWhenItWasCompleted()
    {
        var completedAt = PlannedEnd.AddMinutes(-45);

        var window = AvailabilityDayService.Window(
            TripStatus.Completed, PlannedStart, PlannedEnd, PlannedStart, completedAt, PlannedEnd.AddDays(1));

        Assert.Equal(completedAt, window.End);
    }

    [Fact]
    public void AWindow_NeverEndsBeforeItStarts()
    {
        // Started after its planned end and completed with no time recorded: zero length, not negative.
        var startedAt = PlannedEnd.AddHours(1);

        var window = AvailabilityDayService.Window(TripStatus.Completed, PlannedStart, PlannedEnd, startedAt, null, DayEnd);

        Assert.Equal(window.Start, window.End);
    }

    [Theory]
    [InlineData(-60, "00:00")]   // the day before
    [InlineData(0, "00:00")]     // midnight
    [InlineData(570, "09:30")]
    [InlineData(1439, "23:59")]
    [InlineData(1440, "24:00")]  // next midnight
    [InlineData(1500, "24:00")]  // the day after
    public void ClockTime_IsSriLankanAndClippedToTheDay(int minutesIntoDay, string expected)
    {
        var instant = DayStart.AddMinutes(minutesIntoDay);

        Assert.Equal(expected, AvailabilityDayService.ClockTime(instant, DayStart, DayEnd));
    }

    [Fact]
    public void PeakOverlap_CountsTheMostTripsAtOnce()
    {
        var intervals = new[]
        {
            (PlannedStart, PlannedStart.AddHours(4)),
            (PlannedStart.AddHours(1), PlannedStart.AddHours(5)),
            (PlannedStart.AddHours(2), PlannedStart.AddHours(3)),
            (PlannedStart.AddHours(6), PlannedStart.AddHours(8)),
        };

        Assert.Equal(3, AvailabilityDayService.PeakOverlap(intervals));
    }

    [Fact]
    public void PeakOverlap_BackToBackTrips_DontOverlap()
    {
        var intervals = new[]
        {
            (PlannedStart, PlannedEnd),
            (PlannedEnd, PlannedEnd.AddHours(2)),
        };

        Assert.Equal(1, AvailabilityDayService.PeakOverlap(intervals));
    }

    [Fact]
    public void PeakOverlap_NoTrips_IsZero() =>
        Assert.Equal(0, AvailabilityDayService.PeakOverlap([]));

    [Theory]
    [InlineData("Ruwan Silva", "RS")]
    [InlineData("chaminda  fernando", "CF")]
    [InlineData("Mohamed Rizwan Ali", "MR")]
    [InlineData("Madonna", "M")]
    public void Initials_TakeTheFirstTwoNames(string name, string expected) =>
        Assert.Equal(expected, AvailabilityDayService.Initials(name));
}
