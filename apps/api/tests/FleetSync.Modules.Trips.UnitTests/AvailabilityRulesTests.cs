using FleetSync.Modules.Auth.Contracts;
using FleetSync.Modules.Fleet.Contracts;
using FleetSync.Modules.Trips.Application.Availability;
using FleetSync.Modules.Trips.Application.Common;
using static FleetSync.Modules.Trips.Application.Availability.AvailabilityRules;

namespace FleetSync.Modules.Trips.UnitTests;

/// <summary>The fixed availability rules of trips-availability-plan.md §5.</summary>
public sealed class AvailabilityRulesTests
{
    // 12 Dec 2026, 18:00 in Sri Lanka (UTC+05:30).
    private static readonly DateTimeOffset TripEnd = new(2026, 12, 12, 12, 30, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(DriverLicenceClass.Light, VehicleType.Light5t, false)]
    [InlineData(DriverLicenceClass.LightLorry, VehicleType.Light5t, true)]
    [InlineData(DriverLicenceClass.Heavy, VehicleType.Light5t, true)]
    [InlineData(DriverLicenceClass.HeavyTrailer, VehicleType.Light5t, true)]
    [InlineData(DriverLicenceClass.LightLorry, VehicleType.Heavy9t, false)]
    [InlineData(DriverLicenceClass.Heavy, VehicleType.Heavy9t, true)]
    [InlineData(DriverLicenceClass.HeavyTrailer, VehicleType.Heavy9t, true)]
    [InlineData(DriverLicenceClass.LightLorry, VehicleType.Heavy14t, false)]
    [InlineData(DriverLicenceClass.Heavy, VehicleType.Heavy14t, true)]
    [InlineData(DriverLicenceClass.HeavyTrailer, VehicleType.Heavy14t, true)]
    public void LicenceClasses_DriveTheVehicleTypesInThePlan(DriverLicenceClass licence, VehicleType type, bool expected) =>
        Assert.Equal(expected, CanDrive(licence, type));

    [Fact]
    public void AnAvailableVehicleOfTheQuotedTypeWithRoom_Fits() =>
        Assert.Empty(VehicleReasons(Vehicle(VehicleType.Heavy9t, 9), VehicleType.Heavy9t, 6200));

    [Fact]
    public void ALargerVehicleType_Fits() =>
        Assert.Empty(VehicleReasons(Vehicle(VehicleType.Heavy14t, 14), VehicleType.Light5t, 3000));

    [Fact]
    public void ASmallerVehicleType_IsTooSmall() =>
        Assert.Equal([Reasons.VehicleTypeTooSmall], VehicleReasons(Vehicle(VehicleType.Light5t, 5), VehicleType.Heavy9t, 3000));

    [Fact]
    public void CargoHeavierThanTheCapacity_IsOverCapacity() =>
        Assert.Equal([Reasons.OverCapacity], VehicleReasons(Vehicle(VehicleType.Heavy9t, 6), VehicleType.Heavy9t, 6001));

    [Fact]
    public void CargoExactlyAtCapacity_Fits() =>
        Assert.Empty(VehicleReasons(Vehicle(VehicleType.Heavy9t, 6.2m), VehicleType.Heavy9t, 6200));

    [Theory]
    [InlineData(VehicleStatus.UnderMaintenance, Reasons.UnderMaintenance)]
    [InlineData(VehicleStatus.OutOfService, Reasons.OutOfService)]
    [InlineData(VehicleStatus.Retired, Reasons.Retired)]
    public void AVehicleThatIsNotAvailable_SaysWhy(VehicleStatus status, string reason) =>
        Assert.Equal([reason], VehicleReasons(Vehicle(VehicleType.Heavy9t, 9, status), VehicleType.Heavy9t, 100));

    [Fact]
    public void ADriverWithAValidLicence_Fits() =>
        Assert.Empty(DriverReasons(Driver(DriverLicenceClass.Heavy, new DateOnly(2028, 1, 1)), VehicleType.Heavy9t, TripEnd));

    [Fact]
    public void ALicenceExpiringOnTheSriLankanDayTheTripEnds_IsStillValid() =>
        Assert.Empty(DriverReasons(Driver(DriverLicenceClass.Heavy, new DateOnly(2026, 12, 12)), VehicleType.Heavy9t, TripEnd));

    [Fact]
    public void ALicenceExpiringTheDayBefore_IsExpired() =>
        Assert.Equal([Reasons.LicenceExpired],
            DriverReasons(Driver(DriverLicenceClass.Heavy, new DateOnly(2026, 12, 11)), VehicleType.Heavy9t, TripEnd));

    [Fact]
    public void TheExpiryDay_IsTakenInSriLankanTime()
    {
        // 19:00 UTC on the 12th is already 00:30 on the 13th in Sri Lanka, so a licence ending on the 12th is too old.
        var lateEnd = new DateTimeOffset(2026, 12, 12, 19, 0, 0, TimeSpan.Zero);

        Assert.Equal([Reasons.LicenceExpired],
            DriverReasons(Driver(DriverLicenceClass.Heavy, new DateOnly(2026, 12, 12)), VehicleType.Heavy9t, lateEnd));
    }

    [Fact]
    public void AMissingExpiry_CountsAsNotValid() =>
        Assert.Equal([Reasons.LicenceExpiryUnknown], DriverReasons(Driver(DriverLicenceClass.Heavy, null), VehicleType.Heavy9t, TripEnd));

    [Fact]
    public void TheWrongLicenceClass_IsReported() =>
        Assert.Equal([Reasons.LicenceClass],
            DriverReasons(Driver(DriverLicenceClass.LightLorry, new DateOnly(2028, 1, 1)), VehicleType.Heavy14t, TripEnd));

    [Fact]
    public void AnInactiveDriver_IsReported() =>
        Assert.Contains(Reasons.AccountInactive,
            DriverReasons(Driver(DriverLicenceClass.Heavy, new DateOnly(2028, 1, 1), active: false), VehicleType.Heavy9t, TripEnd));

    [Fact]
    public void AnInactiveMechanic_IsReported()
    {
        Assert.Equal([Reasons.AccountInactive], MechanicReasons(new StaffMechanic(Guid.NewGuid(), "M", null, null, false)));
        Assert.Empty(MechanicReasons(new StaffMechanic(Guid.NewGuid(), "M", null, null, true)));
    }

    [Fact]
    public void LockKeys_DifferPerResourceKind_AndAreStable()
    {
        var id = Guid.NewGuid();

        var vehicle = TripBookings.LockKey(TripBookings.Resource.Vehicle, id);
        var driver = TripBookings.LockKey(TripBookings.Resource.Driver, id);

        Assert.NotEqual(vehicle, driver);
        Assert.Equal(driver, TripBookings.LockKey(TripBookings.Resource.Driver, id));
        Assert.NotEqual(driver, TripBookings.LockKey(TripBookings.Resource.Driver, Guid.NewGuid()));
    }

    [Fact]
    public void WeekStart_IsMondayMidnightInSriLanka()
    {
        // Thursday 10 Dec 2026, 10:00 UTC → the week began Monday 7 Dec 00:00 +05:30 = Sunday 6 Dec 18:30 UTC.
        var start = LocalTime.WeekStart(new DateTimeOffset(2026, 12, 10, 10, 0, 0, TimeSpan.Zero));

        Assert.Equal(new DateTimeOffset(2026, 12, 6, 18, 30, 0, TimeSpan.Zero), start);
    }

    private static VehicleInfo Vehicle(VehicleType type, decimal capacityTonnes, VehicleStatus status = VehicleStatus.Available) =>
        new(Guid.NewGuid(), "WP CAB-4521", "Isuzu", "Forward", type, capacityTonnes, "Colombo", status, 50_000);

    private static StaffDriver Driver(DriverLicenceClass licence, DateOnly? expiry, bool active = true) =>
        new(Guid.NewGuid(), "Kasun Perera", null, null, active, licence, expiry);
}
