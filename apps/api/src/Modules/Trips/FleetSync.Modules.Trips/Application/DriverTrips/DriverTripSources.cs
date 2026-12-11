namespace FleetSync.Modules.Trips.Application.DriverTrips;

// Data the driver screens need from modules whose contracts don't exist yet. Each has a draft implementation in
// Infrastructure/Drafts; replace it with the owning module's contract when that is merged (DI-39, DI-40).

/// <summary>Driver profile details that IStaffDirectory doesn't give (DI-39).</summary>
internal interface IDriverProfileDetails
{
    Task<DriverProfileDetails> FindAsync(Guid driverUserId, CancellationToken cancellationToken);
}

internal sealed record DriverProfileDetails(
    string? LicenceNumber, string? Address, DateTimeOffset? MemberSince, DateTimeOffset? LastSignInAt)
{
    public static readonly DriverProfileDetails Unknown = new(null, null, null, null);
}

/// <summary>Order details a trip doesn't copy when it is created (DI-40).</summary>
internal interface ITripOrderDetails
{
    /// <summary>Details per order id; orders it knows nothing about are left out.</summary>
    Task<IReadOnlyDictionary<Guid, TripOrderDetails>> FindAsync(
        IReadOnlyCollection<Guid> orderIds, CancellationToken cancellationToken);
}

/// <param name="CustomerContactName">The customer contact who placed the order ("Ruwini Fonseka").</param>
/// <param name="PickupPlaceName">"Colombo Pharma warehouse" (DI-36).</param>
internal sealed record TripOrderDetails(string? CustomerContactName, string? PickupPlaceName, string? DestinationPlaceName);
