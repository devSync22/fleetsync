using FleetSync.Modules.Fleet.Contracts;

namespace FleetSync.Modules.Fleet.Infrastructure.Seeding;

/// <summary>One development vehicle.</summary>
internal sealed record SeedVehicle(
    string Plate, string Make, string Model, VehicleType Type, decimal CapacityTonnes, string HomeBase, int OdometerKm);

/// <summary>
/// The vehicles the coordinator web mocks show (trips/mocks, availability/mocks, customer-orders/mocks), so the
/// screens look the same on the API. Odometer values are the trip start readings in the Trips mock; vehicles the
/// mocks give no reading for have made-up ones. The type follows the capacity: up to 5 t light-5, up to 9 t heavy-9,
/// larger heavy-14.
/// </summary>
internal static class DevVehicleSeeds
{
    public static IReadOnlyList<SeedVehicle> Vehicles { get; } =
    [
        // Create trip / Availability candidates.
        new("WP LB-4521", "Isuzu", "Forward", VehicleType.Heavy14t, 16, "Kurunegala yard", 187_400),
        new("WP LC-1188", "Tata", "1615", VehicleType.Heavy14t, 15, "Kurunegala yard", 142_880),
        new("NW LE-7730", "Ashok Leyland", "Ecomet", VehicleType.Heavy14t, 14, "Kuliyapitiya", 121_560),
        new("WP LD-3302", "Mitsubishi Fuso", "Fighter", VehicleType.Heavy14t, 12, "Colombo depot", 98_450),
        new("WP LH-2045", "Isuzu", "Elf", VehicleType.Light5t, 3.5m, "Colombo depot", 64_310),
        new("CP LK-6612", "Tata", "Ace", VehicleType.Light5t, 1, "Kandy depot", 38_920),
        new("CP LF-2210", "Ashok Leyland", "Ecomet", VehicleType.Heavy14t, 14, "Kandy depot", 203_790),
        new("WP LA-9087", "Isuzu", "NPR", VehicleType.Light5t, 5, "Colombo depot", 52_140),
        new("WP LC-4410", "Tata", "Ultra", VehicleType.Heavy9t, 9, "Colombo depot", 174_330),
        new("SP LG-5521", "Isuzu", "Forward", VehicleType.Heavy14t, 12, "Galle depot", 61_215),

        // Vehicles of the completed trips in the Trips mock (no details there, so make and capacity are made up).
        new("CP LH-1907", "Isuzu", "Elf", VehicleType.Light5t, 3.5m, "Kandy depot", 88_120),
        new("CP LJ-2284", "Isuzu", "Forward", VehicleType.Heavy14t, 12, "Kandy depot", 132_600),
        new("WP LA-5012", "Tata", "1615", VehicleType.Heavy14t, 15, "Colombo depot", 76_540),
        new("NW LF-3390", "Tata", "Ultra", VehicleType.Heavy9t, 9, "Kurunegala yard", 54_210),
        new("CP LG-4471", "Ashok Leyland", "Ecomet", VehicleType.Heavy14t, 14, "Kandy depot", 167_300),
        new("WP LE-6120", "Isuzu", "NPR", VehicleType.Light5t, 5, "Colombo depot", 45_980),
        new("SP LH-7731", "Mitsubishi Fuso", "Canter", VehicleType.Light5t, 4, "Galle depot", 112_450),
        new("WP LK-8803", "Mitsubishi Fuso", "Fighter", VehicleType.Heavy14t, 12, "Colombo depot", 98_760),
        new("WP LB-9145", "Isuzu", "Elf", VehicleType.Light5t, 3.5m, "Colombo depot", 39_870),
    ];
}
