using FleetSync.Modules.Orders.Application.CustomerOrders;
using FleetSync.Modules.Trips.Contracts;
using static FleetSync.Modules.Orders.UnitTests.TestData;

namespace FleetSync.Modules.Orders.UnitTests;

/// <summary>The trip on the customer's Order details, as ITripsForCustomers (Trips.Contracts) gives it.</summary>
public sealed class CustomerOrderTripTests
{
    private static readonly CustomerTrip InProgress = new(
        "TRP-2202",
        "in-progress",
        "WP LC-4410",
        "Saman Wijesinghe",
        Now.AddDays(2),
        Now.AddDays(2).AddHours(5),
        Now.AddDays(2).AddMinutes(15),
        Now.AddDays(2).AddMinutes(40),
        null);

    [Fact]
    public void Details_IncludeTheTrip_VehicleDriverWindowAndSteps()
    {
        var response = CustomerOrderDetailService.ToResponse(QuotedOrder(), InProgress);

        Assert.Equal("TRP-2202", response.TripNumber);
        Assert.Equal(
            new CustomerTripResponse(
                "TRP-2202", "in-progress", "WP LC-4410", "Saman Wijesinghe",
                Now.AddDays(2), Now.AddDays(2).AddHours(5), Now.AddDays(2).AddMinutes(15), Now.AddDays(2).AddMinutes(40), null),
            response.Trip);
    }

    [Fact]
    public void ADraftTrip_HasNoVehicleOrDriver()
    {
        var draft = InProgress with { Status = "draft", VehiclePlate = null, DriverName = null, StartedAt = null, CargoPickedUpAt = null };

        var trip = CustomerOrderDetailService.ToResponse(QuotedOrder(), draft).Trip!;

        Assert.Equal("draft", trip.Status);
        Assert.Null(trip.VehiclePlate);
        Assert.Null(trip.DriverName);
    }

    [Fact]
    public void WithoutATrip_TheTripIsNull()
    {
        var response = CustomerOrderDetailService.ToResponse(QuotedOrder());

        Assert.Null(response.Trip);
        Assert.Null(response.TripNumber);
    }
}
