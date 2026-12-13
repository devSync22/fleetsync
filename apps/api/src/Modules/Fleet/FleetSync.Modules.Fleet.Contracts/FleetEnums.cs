using System.Text.Json.Serialization;

namespace FleetSync.Modules.Fleet.Contracts;

// Stored as strings; sent as kebab-case JSON by the host's settings ("under-maintenance").

/// <summary>
/// Vehicle classes (DI-11): the same values quotations are priced for. The JSON names are pinned to the web's
/// <c>VehicleClass</c> values; kebab-casing the member names would give "light5t".
/// Declared in size order, so a larger type compares greater.
/// </summary>
public enum VehicleType
{
    [JsonStringEnumMemberName("light-5")]
    Light5t,

    [JsonStringEnumMemberName("heavy-9")]
    Heavy9t,

    [JsonStringEnumMemberName("heavy-14")]
    Heavy14t,
}

/// <summary>
/// Whether a vehicle can be given trips at all. "On trip" is not a status: it is worked out from trips
/// (trips-availability-plan.md §5).
/// </summary>
public enum VehicleStatus
{
    Available,
    UnderMaintenance,
    OutOfService,
    Retired,
}

/// <summary>Where an odometer reading came from (DI-10).</summary>
public enum OdometerSource
{
    TripStart,
    TripEnd,
    Maintenance,
    Manual,
}
