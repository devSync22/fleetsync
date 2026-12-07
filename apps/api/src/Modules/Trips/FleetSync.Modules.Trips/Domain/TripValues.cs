using FleetSync.Modules.Fleet.Contracts;

namespace FleetSync.Modules.Trips.Domain;

/// <summary>A pickup or destination, copied from the order. No coordinates: FleetSync has no GPS or maps.</summary>
internal sealed record TripStop(string Address, string City, string? ContactName = null, string? ContactPhone = null);

/// <summary>The cargo, copied from the order. <see cref="Type"/> is the API value (<c>pallets</c>, <c>bags</c>…).</summary>
internal sealed record TripCargo(
    string Type,
    string Description,
    decimal WeightKg,
    int UnitsCount,
    string? UnitsDetail = null,
    string? Handling = null,
    string? Note = null);

/// <summary>
/// What a trip copies from its order when it is created (trips-availability-plan.md §4), so trip lists and the driver
/// app need no call to the Orders module. <see cref="VehicleType"/> is the type the order was quoted for: the
/// smallest vehicle that may carry it.
/// </summary>
internal sealed record TripOrder(
    Guid OrderId,
    string OrderNumber,
    string CustomerName,
    TripStop Pickup,
    TripStop Destination,
    DateTimeOffset PickupAt,
    DateTimeOffset? DeliverBy,
    TripCargo Cargo,
    int? DistanceKm,
    VehicleType VehicleType);
