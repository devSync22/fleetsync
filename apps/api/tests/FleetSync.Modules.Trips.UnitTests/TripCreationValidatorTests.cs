using FleetSync.Modules.Trips.Application.CoordinatorTrips;

namespace FleetSync.Modules.Trips.UnitTests;

public sealed class TripCreationValidatorTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 12, 3, 0, 0, TimeSpan.Zero);

    private readonly CreateTripRequestValidator _create = new();
    private readonly TripCandidatesQueryValidator _candidates = new();

    [Fact]
    public void ADraft_NeedsOnlyTheOrderNumber() =>
        Assert.True(_create.Validate(Request()).IsValid);

    [Fact]
    public void AFullAssignment_IsValid() =>
        Assert.True(_create.Validate(Request() with
        {
            VehicleId = Guid.NewGuid(), DriverUserId = Guid.NewGuid(), MechanicUserId = Guid.NewGuid(),
            PlannedStart = Start, PlannedEnd = Start.AddHours(6),
        }).IsValid);

    [Fact]
    public void APartialAssignment_IsRefused()
    {
        var result = _create.Validate(Request() with { VehicleId = Guid.NewGuid(), DriverUserId = Guid.NewGuid() });

        Assert.Contains(result.Errors, e => e.PropertyName == nameof(CreateTripRequest.VehicleId));
    }

    [Fact]
    public void OnlyOneOfTheTimes_IsRefused()
    {
        Assert.False(_create.Validate(Request() with { PlannedStart = Start }).IsValid);
        Assert.False(_create.Validate(Request() with { PlannedEnd = Start }).IsValid);
    }

    [Fact]
    public void AnEndBeforeTheStart_IsRefused() =>
        Assert.False(_create.Validate(Request() with { PlannedStart = Start, PlannedEnd = Start.AddMinutes(-1) }).IsValid);

    [Fact]
    public void AWindowLongerThanAWeek_IsRefused() =>
        Assert.False(_create.Validate(Request() with { PlannedStart = Start, PlannedEnd = Start.AddDays(8) }).IsValid);

    [Fact]
    public void ALongNoteOrAMissingOrder_IsRefused()
    {
        Assert.False(_create.Validate(Request() with { Note = new string('x', 501) }).IsValid);
        Assert.False(_create.Validate(Request() with { OrderNumber = "" }).IsValid);
    }

    [Fact]
    public void EmptyIds_AreRefused() =>
        Assert.False(_create.Validate(Request() with
        {
            VehicleId = Guid.Empty, DriverUserId = Guid.NewGuid(), MechanicUserId = Guid.NewGuid(),
        }).IsValid);

    [Fact]
    public void CandidatesQuery_NeedsAnOrder_AndAWholeWindow()
    {
        Assert.True(_candidates.Validate(new TripCandidatesQuery("ORD-1045", null, null)).IsValid);
        Assert.False(_candidates.Validate(new TripCandidatesQuery(null, null, null)).IsValid);
        Assert.False(_candidates.Validate(new TripCandidatesQuery("ORD-1045", Start, null)).IsValid);
        Assert.False(_candidates.Validate(new TripCandidatesQuery("ORD-1045", Start, Start)).IsValid);
    }

    private static CreateTripRequest Request() => new("ORD-1045", null, null, null, null, null, null);
}
