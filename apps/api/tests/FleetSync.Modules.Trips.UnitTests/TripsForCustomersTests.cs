using FleetSync.Modules.Trips.Application.ForCustomers;
using FleetSync.Modules.Trips.Domain;
using static FleetSync.Modules.Trips.UnitTests.TestData;

namespace FleetSync.Modules.Trips.UnitTests;

/// <summary>ITripsForCustomers (Trips.Contracts): which trip is the order's current one, and how it maps.</summary>
public sealed class TripsForCustomersTests
{
    private static Trip DraftCreatedAt(DateTimeOffset createdAt, string tripNumber)
    {
        var order = Order();
        var (start, end) = Trip.DefaultWindow(order.PickupAt, order.DeliverBy);
        return Trip.Create(tripNumber, order, start, end, Coordinator, null, createdAt);
    }

    [Fact]
    public void Draft_HasNoVehicleOrDriver_EvenIfSomeWereLookedUp()
    {
        var trip = Draft();

        var customer = TripsForCustomers.ToCustomerTrip(trip, "WP LC-4410", "Saman Wijesinghe");

        Assert.Equal("TRP-2300", customer.TripNumber);
        Assert.Equal("draft", customer.Status);
        Assert.Null(customer.VehiclePlate);
        Assert.Null(customer.DriverName);
        Assert.Equal(trip.PlannedStart, customer.PlannedStart);
        Assert.Equal(trip.PlannedEnd, customer.PlannedEnd);
        Assert.Null(customer.StartedAt);
    }

    [Fact]
    public void AssignedTrip_ShowsTheVehicleAndDriver()
    {
        var customer = TripsForCustomers.ToCustomerTrip(Assigned(), "WP LC-4410", "Saman Wijesinghe");

        Assert.Equal(("assigned", "WP LC-4410", "Saman Wijesinghe"), (customer.Status, customer.VehiclePlate, customer.DriverName));
    }

    [Fact]
    public void TripInProgress_HasItsStepTimes()
    {
        var trip = Started();
        trip.RecordPickup(Driver, "Sunil (store keeper)", PickupCargoCondition.AllLoaded, null, PickupAt.AddMinutes(20));

        var customer = TripsForCustomers.ToCustomerTrip(trip, "WP LC-4410", null);

        Assert.Equal("in-progress", customer.Status);
        Assert.Equal(PickupAt.AddMinutes(-15), customer.StartedAt);
        Assert.Equal(PickupAt.AddMinutes(20), customer.CargoPickedUpAt);
        Assert.Null(customer.CompletedAt);
        Assert.Null(customer.DriverName);
    }

    [Fact]
    public void CurrentTrip_IsTheOneNotCancelled_EvenIfACancelledOneIsNewer()
    {
        var active = DraftCreatedAt(Now, "TRP-A");
        var cancelled = DraftCreatedAt(Now.AddHours(1), "TRP-B");
        cancelled.Cancel(Coordinator, "Wrong vehicle", Now.AddHours(2));

        Assert.Same(active, TripsForCustomers.CurrentOf([cancelled, active]));
    }

    [Fact]
    public void CurrentTrip_IsTheLatestCancelledOne_WhenAllAreCancelled_AndNullWithoutTrips()
    {
        var older = DraftCreatedAt(Now, "TRP-A");
        older.Cancel(Coordinator, "Customer closed the site", Now.AddMinutes(10));
        var newer = DraftCreatedAt(Now.AddHours(1), "TRP-B");
        newer.Cancel(Coordinator, "Customer closed the site", Now.AddHours(2));

        Assert.Same(newer, TripsForCustomers.CurrentOf([older, newer]));
        Assert.Null(TripsForCustomers.CurrentOf([]));
    }
}
