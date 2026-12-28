using FleetSync.Modules.Auth.Contracts;
using FleetSync.Modules.Fleet.Contracts;
using FleetSync.Modules.Trips.Application.Common;

namespace FleetSync.Modules.Trips.Application.Availability;

/// <summary>
/// The fixed rules of trips-availability-plan.md §5 that don't depend on other trips: vehicle status, size and capacity;
/// driver account and licence; mechanic account. Each check returns reason codes (empty = fits), which the candidates
/// list shows and the create endpoint turns into an error. Overlaps with other trips are checked by
/// <see cref="TripBookings"/>.
/// </summary>
internal static class AvailabilityRules
{
    /// <summary>Reason codes, sent to the web as they are.</summary>
    public static class Reasons
    {
        public const string UnderMaintenance = "under-maintenance";
        public const string OutOfService = "out-of-service";
        public const string Retired = "retired";
        public const string VehicleTypeTooSmall = "vehicle-type-too-small";
        public const string OverCapacity = "over-capacity";
        public const string AccountInactive = "account-inactive";
        public const string LicenceClass = "licence-class";
        public const string LicenceExpired = "licence-expired";
        public const string LicenceExpiryUnknown = "licence-expiry-unknown";

        /// <summary>Another active trip overlaps the window (with the turnaround buffer).</summary>
        public const string Booked = "booked";

        /// <summary>The mechanic already supports the maximum number of overlapping trips (DI-09).</summary>
        public const string FullyBooked = "fully-booked";

        /// <summary>Reasons that mean "the vehicle can't carry this order" rather than "it's busy".</summary>
        public static readonly IReadOnlySet<string> VehicleSize = new HashSet<string> { VehicleTypeTooSmall, OverCapacity };

        public static readonly IReadOnlySet<string> Licence =
            new HashSet<string> { LicenceClass, LicenceExpired, LicenceExpiryUnknown };
    }

    /// <summary>Licence groups that may drive each vehicle type (§5).</summary>
    public static bool CanDrive(DriverLicenceClass licence, VehicleType vehicleType) => vehicleType switch
    {
        VehicleType.Light5t => licence is DriverLicenceClass.LightLorry or DriverLicenceClass.Heavy or DriverLicenceClass.HeavyTrailer,
        VehicleType.Heavy9t or VehicleType.Heavy14t => licence is DriverLicenceClass.Heavy or DriverLicenceClass.HeavyTrailer,
        _ => false,
    };

    /// <summary>
    /// Status available, type at least the quoted one (the enum is in size order), capacity at least the cargo weight.
    /// </summary>
    public static List<string> VehicleReasons(VehicleInfo vehicle, VehicleType requiredType, decimal cargoWeightKg)
    {
        var reasons = new List<string>();
        switch (vehicle.Status)
        {
            case VehicleStatus.UnderMaintenance:
                reasons.Add(Reasons.UnderMaintenance);
                break;
            case VehicleStatus.OutOfService:
                reasons.Add(Reasons.OutOfService);
                break;
            case VehicleStatus.Retired:
                reasons.Add(Reasons.Retired);
                break;
        }

        if (vehicle.VehicleType < requiredType)
        {
            reasons.Add(Reasons.VehicleTypeTooSmall);
        }

        if (vehicle.CapacityTonnes * 1000m < cargoWeightKg)
        {
            reasons.Add(Reasons.OverCapacity);
        }

        return reasons;
    }

    /// <summary>
    /// The driver needs an active account and a licence that can drive <paramref name="vehicleType"/> (when one is
    /// chosen) and is valid on the Sri Lankan day the trip ends. A missing expiry counts as not valid (IStaffDirectory).
    /// </summary>
    public static List<string> DriverReasons(StaffDriver driver, VehicleType? vehicleType, DateTimeOffset plannedEnd)
    {
        var reasons = new List<string>();
        if (!driver.IsActive)
        {
            reasons.Add(Reasons.AccountInactive);
        }

        if (vehicleType is { } type && !CanDrive(driver.LicenceClass, type))
        {
            reasons.Add(Reasons.LicenceClass);
        }

        if (driver.LicenceExpiry is null)
        {
            reasons.Add(Reasons.LicenceExpiryUnknown);
        }
        else if (!driver.LicenceValidOn(LocalTime.DayOf(plannedEnd)))
        {
            reasons.Add(Reasons.LicenceExpired);
        }

        return reasons;
    }

    public static List<string> MechanicReasons(StaffMechanic mechanic) =>
        mechanic.IsActive ? [] : [Reasons.AccountInactive];
}
