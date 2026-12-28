using FleetSync.Modules.Fleet.Contracts;
using FleetSync.Modules.Fleet.Domain;

namespace FleetSync.Modules.Fleet.UnitTests;

public sealed class VehicleTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 6, 4, 30, 0, TimeSpan.Zero);
    private static readonly Guid DriverId = Guid.CreateVersion7();

    private static Vehicle NewVehicle(int odometerKm = 100_000) => Vehicle.Register(
        "WP LB-4521", "Isuzu", "Forward", VehicleType.Heavy14t, 16, "Kurunegala yard", odometerKm, null, Now);

    [Fact]
    public void Register_StartsAvailable_WithAManualFirstReading()
    {
        var vehicle = NewVehicle(187_400);

        Assert.Equal(VehicleStatus.Available, vehicle.Status);
        Assert.Equal(187_400, vehicle.CurrentOdometerKm);
        var reading = Assert.Single(vehicle.Readings);
        Assert.Equal(187_400, reading.ValueKm);
        Assert.Equal(OdometerSource.Manual, reading.Source);
        Assert.Equal(vehicle.Id, reading.VehicleId);
        Assert.NotEqual(Guid.Empty, vehicle.Id);
    }

    [Theory]
    [InlineData("wp lb-4521", "WP LB-4521")]
    [InlineData("  WP   LB-4521 ", "WP LB-4521")]
    [InlineData("WP\tLB-4521", "WP LB-4521")]
    public void Plate_IsNormalised(string typed, string stored) =>
        Assert.Equal(stored, Vehicle.NormalizePlate(typed));

    [Fact]
    public void Register_TrimsText_AndDropsAnEmptyMake()
    {
        var vehicle = Vehicle.Register(" cp lk-6612 ", "  ", " Ace ", VehicleType.Light5t, 1, " Kandy depot ", 0, null, Now);

        Assert.Equal("CP LK-6612", vehicle.Plate);
        Assert.Null(vehicle.Make);
        Assert.Equal("Ace", vehicle.Model);
        Assert.Equal("Kandy depot", vehicle.HomeBase);
    }

    [Fact]
    public void Register_RefusesNoCapacity_AndANegativeOdometer()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Vehicle.Register("WP LA-1", null, "NPR", VehicleType.Light5t, 0, "Colombo depot", 0, null, Now));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Vehicle.Register("WP LA-1", null, "NPR", VehicleType.Light5t, 5, "Colombo depot", -1, null, Now));
    }

    [Fact]
    public void RecordReading_MovesTheOdometerForward()
    {
        var vehicle = NewVehicle(100_000);

        var reading = vehicle.RecordReading(100_250, OdometerSource.TripEnd, DriverId, Now.AddHours(5));

        Assert.Equal(100_250, vehicle.CurrentOdometerKm);
        Assert.Equal(2, vehicle.Readings.Count);
        Assert.Equal(OdometerSource.TripEnd, reading.Source);
        Assert.Equal(DriverId, reading.RecordedByUserId);
    }

    [Fact]
    public void RecordReading_AllowsTheSameValue()
    {
        // A trip starts where the previous one ended.
        var vehicle = NewVehicle(100_000);

        vehicle.RecordReading(100_000, OdometerSource.TripStart, DriverId, Now);

        Assert.Equal(100_000, vehicle.CurrentOdometerKm);
    }

    [Fact]
    public void RecordReading_RefusesALowerValue()
    {
        var vehicle = NewVehicle(100_000);

        var error = Assert.Throws<FleetRuleException>(() =>
            vehicle.RecordReading(99_999, OdometerSource.TripStart, DriverId, Now));

        Assert.Equal(FleetErrorCodes.OdometerBelowLast, error.Code);
        Assert.Equal(100_000, vehicle.CurrentOdometerKm);
        Assert.Single(vehicle.Readings);
        Assert.False(vehicle.CanRecord(99_999));
    }

    [Fact]
    public void ChangeStatus_ARetiredVehicleStaysRetired()
    {
        var vehicle = NewVehicle();
        vehicle.ChangeStatus(VehicleStatus.UnderMaintenance);
        vehicle.ChangeStatus(VehicleStatus.Retired);

        Assert.Throws<FleetRuleException>(() => vehicle.ChangeStatus(VehicleStatus.Available));
        Assert.Equal(VehicleStatus.Retired, vehicle.Status);
    }

    [Fact]
    public void VehicleTypes_AreDeclaredInSizeOrder()
    {
        // Trips relies on this: a vehicle fits a quotation when its type is the quoted one or larger.
        Assert.True(VehicleType.Light5t < VehicleType.Heavy9t);
        Assert.True(VehicleType.Heavy9t < VehicleType.Heavy14t);
    }

    [Fact]
    public void VehicleInfo_DescribesMakeAndModel()
    {
        var info = new VehicleInfo(Guid.Empty, "WP LB-4521", "Isuzu", "Forward", VehicleType.Heavy14t, 16, "x",
            VehicleStatus.Available, 0);

        Assert.Equal("Isuzu Forward", info.Description);
        Assert.Equal("Forward", (info with { Make = null }).Description);
    }
}
