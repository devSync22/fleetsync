using FleetSync.Modules.Fleet.Contracts;
using FleetSync.Modules.Trips.Domain;

namespace FleetSync.Modules.Trips.UnitTests;

internal static class TestData
{
    public static readonly DateTimeOffset Now = new(2026, 12, 7, 2, 30, 0, TimeSpan.Zero);

    /// <summary>Pickup tomorrow 08:00 Sri Lanka time (02:30 UTC).</summary>
    public static readonly DateTimeOffset PickupAt = Now.AddDays(1);

    public static readonly Guid Coordinator = Guid.CreateVersion7();
    public static readonly Guid Driver = Guid.CreateVersion7();
    public static readonly Guid Mechanic = Guid.CreateVersion7();
    public static readonly Guid Vehicle = Guid.CreateVersion7();

    public static TripOrder Order(DateTimeOffset? deliverBy = null) => new(
        Guid.CreateVersion7(),
        "ORD-1053",
        "Lanka Tiles PLC",
        new TripStop("No. 215, Nawala Road", "Nugegoda", "Dilini Perera", "077 214 5590"),
        new TripStop("Kurunegala Distribution Yard", "Kurunegala"),
        PickupAt,
        deliverBy,
        new TripCargo("pallets", "Ceramic tiles", 6200, 12),
        96,
        VehicleType.Heavy9t);

    public static Trip Draft(DateTimeOffset? deliverBy = null)
    {
        var order = Order(deliverBy);
        var (start, end) = Trip.DefaultWindow(order.PickupAt, order.DeliverBy);
        return Trip.Create("TRP-2300", order, start, end, Coordinator, "Gate 2, ask for Sunil", Now);
    }

    public static Trip Assigned()
    {
        var trip = Draft();
        trip.Assign(Vehicle, Driver, Mechanic, Coordinator, null, Now.AddMinutes(5));
        return trip;
    }

    public static Trip Started()
    {
        var trip = Assigned();
        trip.Start(Driver, 174_330, PickupAt.AddMinutes(-15));
        return trip;
    }

    public static Trip PickedUp()
    {
        var trip = Started();
        trip.RecordPickup(Driver, "Sunil (stores)", PickupCargoCondition.AllLoaded, "SL-4471", PickupAt.AddMinutes(20));
        return trip;
    }

    public static Trip Delivered()
    {
        var trip = PickedUp();
        trip.RecordDelivery(Driver, PickupAt.AddHours(4));
        return trip;
    }
}
