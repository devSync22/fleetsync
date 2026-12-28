using FleetSync.Modules.Trips.Domain;
using static FleetSync.Modules.Trips.UnitTests.TestData;

namespace FleetSync.Modules.Trips.UnitTests;

public sealed class TripTests
{
    // ── Create ───────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Create_StartsAsADraft_WithTheOrderCopied()
    {
        var trip = Draft();

        Assert.Equal(TripStatus.Draft, trip.Status);
        Assert.Equal(TripStage.NotStarted, trip.Stage);
        Assert.Equal("ORD-1053", trip.OrderNumber);
        Assert.Equal("Lanka Tiles PLC", trip.CustomerName);
        Assert.Equal("Nugegoda", trip.Pickup.City);
        Assert.Equal(6200, trip.Cargo.WeightKg);
        Assert.Null(trip.VehicleId);
        Assert.Null(trip.DriverUserId);
        Assert.Equal("Gate 2, ask for Sunil", trip.CoordinatorNote);
        Assert.Equal(TripEventType.Created, Assert.Single(trip.Events).Type);
        Assert.False(trip.IsActive);
    }

    [Fact]
    public void Create_CopiesTheOrderValues_SoTripsNeverShareThem()
    {
        // EF Core stores these inside the trip's row; one instance can't belong to two trips.
        var order = Order();
        var first = Trip.Create("TRP-2300", order, PickupAt, PickupAt.AddHours(8), Coordinator, null, Now);
        var second = Trip.Create("TRP-2301", order, PickupAt, PickupAt.AddHours(8), Coordinator, null, Now);

        Assert.NotSame(first.Pickup, second.Pickup);
        Assert.NotSame(first.Cargo, second.Cargo);
        Assert.Equal(first.Pickup, second.Pickup);
    }

    [Fact]
    public void DefaultWindow_RunsFromPickupToDeliverBy()
    {
        var (start, end) = Trip.DefaultWindow(PickupAt, PickupAt.AddHours(5));

        Assert.Equal(PickupAt, start);
        Assert.Equal(PickupAt.AddHours(5), end);
    }

    [Fact]
    public void DefaultWindow_WithoutDeliverBy_IsEightHours()
    {
        var (start, end) = Trip.DefaultWindow(PickupAt, null);

        Assert.Equal(PickupAt.AddHours(8), end);
        Assert.Equal(PickupAt, start);
    }

    [Fact]
    public void Create_RefusesAWindowThatEndsBeforeItStarts() =>
        Assert.Throws<ArgumentException>(() =>
            Trip.Create("TRP-2300", Order(), PickupAt, PickupAt, Coordinator, null, Now));

    // ── Assign and reassign ──────────────────────────────────────────────────────────────────

    [Fact]
    public void Assign_ADraft_MakesItAssigned_AndStartsTheHistory()
    {
        var trip = Draft();

        var assignment = trip.Assign(Vehicle, Driver, Mechanic, Coordinator, null, Now.AddMinutes(5));

        Assert.Equal(TripStatus.Assigned, trip.Status);
        Assert.True(trip.IsActive);
        Assert.Equal((Vehicle, Driver, Mechanic), (trip.VehicleId!.Value, trip.DriverUserId!.Value, trip.MechanicUserId!.Value));
        Assert.True(assignment.IsCurrent);
        Assert.Null(assignment.Reason);
        Assert.Equal(trip.Id, assignment.TripId);
        Assert.Equal(TripEventType.Assigned, trip.Events[^1].Type);
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    public void Assign_NeedsAllThree_VehicleDriverAndMechanic(bool noVehicle, bool noDriver, bool noMechanic)
    {
        // DI-09: a trip never leaves draft without a mechanic.
        var trip = Draft();

        Assert.Throws<ArgumentException>(() => trip.Assign(
            noVehicle ? Guid.Empty : Vehicle,
            noDriver ? Guid.Empty : Driver,
            noMechanic ? Guid.Empty : Mechanic,
            Coordinator, null, Now));
        Assert.Equal(TripStatus.Draft, trip.Status);
    }

    [Fact]
    public void Reassign_ClosesThePreviousAssignment_AndKeepsTheReason()
    {
        var trip = Assigned();
        var otherDriver = Guid.CreateVersion7();

        trip.Assign(Vehicle, otherDriver, Mechanic, Coordinator, "  Kasun is on leave  ", Now.AddHours(1));

        Assert.Equal(otherDriver, trip.DriverUserId);
        Assert.Equal(2, trip.Assignments.Count);
        Assert.Equal(Now.AddHours(1), trip.Assignments[0].EndedAt);
        Assert.True(trip.Assignments[1].IsCurrent);
        Assert.Equal("Kasun is on leave", trip.Assignments[1].Reason);
        Assert.Equal(TripEventType.Reassigned, trip.Events[^1].Type);
        Assert.Single(trip.Assignments, a => a.IsCurrent);
    }

    [Fact]
    public void Reassign_NeedsAReason()
    {
        var trip = Assigned();

        Assert.Throws<ArgumentException>(() => trip.Assign(Vehicle, Driver, Mechanic, Coordinator, " ", Now));
    }

    [Fact]
    public void Assign_AfterTheDriverStarted_IsRefused()
    {
        var trip = Started();

        var error = Assert.Throws<TripRuleException>(() =>
            trip.Assign(Vehicle, Driver, Mechanic, Coordinator, "Breakdown", Now));
        Assert.Equal(TripErrorCodes.InvalidTransition, error.Code);
    }

    [Fact]
    public void Reschedule_BeforeStart_ChangesTheWindow()
    {
        var trip = Assigned();

        trip.Reschedule(PickupAt.AddHours(2), PickupAt.AddHours(9), Coordinator, Now.AddHours(1));

        Assert.Equal(PickupAt.AddHours(2), trip.PlannedStart);
        Assert.Equal(PickupAt.AddHours(9), trip.PlannedEnd);
        Assert.Equal(TripEventType.Rescheduled, trip.Events[^1].Type);
    }

    // ── Driver steps ─────────────────────────────────────────────────────────────────────────

    [Fact]
    public void DriverSteps_InOrder_CompleteTheTrip()
    {
        var trip = Delivered();
        Assert.Equal(TripStage.Delivered, trip.Stage);
        Assert.Equal(TripStatus.InProgress, trip.Status);

        trip.Complete(Driver, 174_426, PickupAt.AddHours(4).AddMinutes(10));

        Assert.Equal(TripStatus.Completed, trip.Status);
        Assert.Equal(TripStage.Delivered, trip.Stage);
        Assert.Equal(174_330, trip.StartOdometerKm);
        Assert.Equal(174_426, trip.EndOdometerKm);
        Assert.False(trip.IsActive);
        Assert.Equal(
            [
                TripEventType.Created, TripEventType.Assigned, TripEventType.Started, TripEventType.PickedUp,
                TripEventType.Delivered, TripEventType.Completed,
            ],
            trip.Events.Select(e => e.Type));
    }

    [Fact]
    public void Pickup_RecordsWhoHandedItOver()
    {
        var trip = PickedUp();

        Assert.Equal(TripStage.PickedUp, trip.Stage);
        Assert.Equal("Sunil (stores)", trip.PickupHandedOverBy);
        Assert.Equal(PickupCargoCondition.AllLoaded, trip.PickupCargoCondition);
        Assert.Equal("SL-4471", trip.PickupSealNumber);
    }

    [Fact]
    public void Start_ADraft_IsAnInvalidStep()
    {
        var trip = Draft();

        // No driver yet, so the step is refused before anything else.
        Assert.ThrowsAny<InvalidOperationException>(() => trip.Start(Driver, 100, Now));
        Assert.Equal(TripStatus.Draft, trip.Status);
    }

    [Fact]
    public void Steps_OutOfOrder_AreRefused()
    {
        var assigned = Assigned();
        var started = Started();

        Assert.Equal(TripErrorCodes.InvalidStep, Assert.Throws<TripRuleException>(() =>
            assigned.RecordPickup(Driver, "Sunil", PickupCargoCondition.AllLoaded, null, Now)).Code);
        Assert.Equal(TripErrorCodes.InvalidStep, Assert.Throws<TripRuleException>(() =>
            started.Complete(Driver, 200_000, Now)).Code);
        Assert.Equal(TripErrorCodes.InvalidStep, Assert.Throws<TripRuleException>(() =>
            started.Start(Driver, 174_400, Now)).Code);
    }

    [Fact]
    public void Steps_ByAnotherDriver_AreRefused()
    {
        var trip = Assigned();

        Assert.Throws<InvalidOperationException>(() => trip.Start(Guid.CreateVersion7(), 174_330, Now));
        Assert.Equal(TripStatus.Assigned, trip.Status);
    }

    [Fact]
    public void Complete_NeedsAnEndingOdometerAboveTheStart()
    {
        var trip = Delivered();

        var error = Assert.Throws<TripRuleException>(() => trip.Complete(Driver, 174_330, Now));

        Assert.Equal(TripErrorCodes.OdometerNotAboveStart, error.Code);
        Assert.Equal(TripStatus.InProgress, trip.Status);
    }

    [Fact]
    public void Complete_ByTheDriver_RecordsTheDriverAndNoReason()
    {
        var trip = Delivered();

        trip.Complete(Driver, 174_426, Now);

        Assert.Equal(Driver, trip.CompletedByUserId);
        Assert.Null(trip.CompletionReason);
    }

    // ── Mark completed by the coordinator (KAN-294) ─────────────────────────────────────────────

    [Fact]
    public void MarkCompleted_AfterTheProofOfDelivery_ClosesTheTripForTheDriver()
    {
        var trip = Delivered();
        Assert.True(trip.CanBeMarkedCompleted);

        trip.MarkCompleted(Coordinator, 174_426, "  Driver's phone died after the delivery  ", Now);

        Assert.Equal(TripStatus.Completed, trip.Status);
        Assert.Equal(174_426, trip.EndOdometerKm);
        Assert.Equal(Now, trip.CompletedAt);
        Assert.Equal(Coordinator, trip.CompletedByUserId);
        Assert.Equal("Driver's phone died after the delivery", trip.CompletionReason);
        var completed = trip.Events[^1];
        Assert.Equal(TripEventType.Completed, completed.Type);
        Assert.Equal(Coordinator, completed.ActorUserId);
        Assert.Equal("174426 km", completed.Detail);
        Assert.False(trip.CanBeMarkedCompleted);
    }

    [Fact]
    public void MarkCompleted_BeforeTheProofOfDelivery_IsRefused()
    {
        var trip = PickedUp();
        Assert.False(trip.CanBeMarkedCompleted);

        var error = Assert.Throws<TripRuleException>(() => trip.MarkCompleted(Coordinator, 174_426, "Phone died", Now));

        Assert.Equal(TripErrorCodes.ProofOfDeliveryRequired, error.Code);
        Assert.Equal(TripStatus.InProgress, trip.Status);
    }

    [Fact]
    public void MarkCompleted_ATripNotInProgress_IsAnInvalidTransition()
    {
        var completed = Delivered();
        completed.Complete(Driver, 174_500, Now);

        foreach (var trip in new[] { Draft(), Assigned(), completed })
        {
            Assert.False(trip.CanBeMarkedCompleted);
            Assert.Equal(TripErrorCodes.InvalidTransition,
                Assert.Throws<TripRuleException>(() => trip.MarkCompleted(Coordinator, 174_600, "Phone died", Now)).Code);
        }
    }

    [Fact]
    public void MarkCompleted_NeedsAReasonAndAnEndingOdometerAboveTheStart()
    {
        var trip = Delivered();

        Assert.Throws<ArgumentException>(() => trip.MarkCompleted(Coordinator, 174_426, " ", Now));
        Assert.Equal(TripErrorCodes.OdometerNotAboveStart,
            Assert.Throws<TripRuleException>(() => trip.MarkCompleted(Coordinator, 174_330, "Phone died", Now)).Code);
        Assert.Equal(TripStatus.InProgress, trip.Status);
    }

    // ── Cancel (DI-06) ───────────────────────────────────────────────────────────────────────

    [Fact]
    public void Cancel_ADraftOrAssignedOrStartedTrip_IsAllowed()
    {
        foreach (var trip in new[] { Draft(), Assigned(), Started() })
        {
            Assert.True(trip.CanBeCancelled);

            trip.Cancel(Coordinator, "  Customer's site closed  ", Now.AddHours(2));

            Assert.Equal(TripStatus.Cancelled, trip.Status);
            Assert.Equal("Customer's site closed", trip.CancellationReason);
            Assert.Equal(Coordinator, trip.CancelledByUserId);
            Assert.Equal(TripEventType.Cancelled, trip.Events[^1].Type);
        }
    }

    [Fact]
    public void Cancel_AfterCargoPickup_IsRefused()
    {
        var trip = PickedUp();

        Assert.False(trip.CanBeCancelled);
        var error = Assert.Throws<TripRuleException>(() => trip.Cancel(Coordinator, "Too late", Now));
        Assert.Equal(TripErrorCodes.CargoPickedUp, error.Code);
        Assert.Equal(TripStatus.InProgress, trip.Status);
    }

    [Fact]
    public void Cancel_NeedsAReason() =>
        Assert.Throws<ArgumentException>(() => Assigned().Cancel(Coordinator, "", Now));

    [Fact]
    public void Cancel_ACompletedTrip_IsAnInvalidTransition()
    {
        var trip = Delivered();
        trip.Complete(Driver, 174_500, Now);

        Assert.Equal(TripErrorCodes.InvalidTransition,
            Assert.Throws<TripRuleException>(() => trip.Cancel(Coordinator, "Oops", Now)).Code);
    }

    [Fact]
    public void ACancelledTrip_RefusesEveryDriverStep_WithTripsCancelled()
    {
        var trip = Assigned();
        trip.Cancel(Coordinator, "Customer's site closed", Now);

        Assert.Equal(TripErrorCodes.Cancelled, Assert.Throws<TripRuleException>(() => trip.Start(Driver, 174_330, Now)).Code);
        Assert.Equal(TripErrorCodes.Cancelled, Assert.Throws<TripRuleException>(() => trip.RecordDelivery(Driver, Now)).Code);
        Assert.False(trip.CanBeChanged);
    }
    // ── The driver's state machine (KAN-310) ────────────────────────────────────────────────────

    public static TheoryData<string, string[]> AllowedSteps => new()
    {
        { "draft", [] },
        { "assigned", ["Start"] },
        { "started", ["Pickup"] },
        // Complete needs the proof of delivery first (KAN-318, DI-42 resolved).
        { "picked-up", ["Deliver"] },
        { "delivered", ["Complete"] },
        { "completed", [] },
        { "cancelled", [] },
    };

    [Theory]
    [MemberData(nameof(AllowedSteps))]
    public void Allows_OnlyTheNextStep(string state, string[] allowed)
    {
        var trip = InState(state);

        Assert.Equal(allowed, Enum.GetValues<DriverStep>().Where(trip.Allows).Select(step => step.ToString()));
    }

    [Fact]
    public void HasDone_FollowsTheTimestamps()
    {
        var trip = PickedUp();

        Assert.True(trip.HasDone(DriverStep.Start));
        Assert.True(trip.HasDone(DriverStep.Pickup));
        Assert.False(trip.HasDone(DriverStep.Deliver));
        Assert.False(trip.HasDone(DriverStep.Complete));
    }

    [Fact]
    public void Complete_BeforeTheProofOfDelivery_IsRefused()
    {
        var trip = PickedUp();

        Assert.Equal(TripErrorCodes.InvalidStep,
            Assert.Throws<TripRuleException>(() => trip.Complete(Driver, 174_500, Now)).Code);
        Assert.Equal(TripStatus.InProgress, trip.Status);
    }

    private static Trip InState(string state)
    {
        switch (state)
        {
            case "draft": return Draft();
            case "assigned": return Assigned();
            case "started": return Started();
            case "picked-up": return PickedUp();
            case "delivered": return Delivered();
            case "completed":
                var completed = Delivered();
                completed.Complete(Driver, 174_500, Now);
                return completed;
            default:
                var cancelled = Assigned();
                cancelled.Cancel(Coordinator, "Customer postponed", Now);
                return cancelled;
        }
    }
}
