using FleetSync.Modules.Trips.Application.DriverTrips;
using Microsoft.Extensions.Hosting;

namespace FleetSync.Modules.Trips.Infrastructure.Drafts;

// Never fake data outside Development: there these return "unknown" and the app shows "Not available yet".
// Development values say "(sample)" so nobody mistakes them for real records.

/// <summary>
/// shortcut: draft of the driver profile details (licence number, address, member since, last sign-in) — replace with
/// the driver-profile contract from Driver &amp; Vehicle Availability (KAN-301, Thamod; the account fields live in
/// Auth, Prasad) when it is merged. DI-39.
/// </summary>
internal sealed class DraftDriverProfileDetails(IHostEnvironment environment) : IDriverProfileDetails
{
    private static readonly DriverProfileDetails Sample = new("B3318772 (sample)", "Kadawatha (sample)", null, null);

    public Task<DriverProfileDetails> FindAsync(Guid driverUserId, CancellationToken cancellationToken) =>
        Task.FromResult(environment.IsDevelopment() ? Sample : DriverProfileDetails.Unknown);
}

/// <summary>
/// shortcut: draft of the order details a trip doesn't copy (customer contact, place names) — replace with an
/// Orders.Contracts lookup from the trip ↔ order integration (KAN-294, Thamod; place names need the DI-36 Orders
/// migration) when it is merged. DI-40.
/// </summary>
internal sealed class DraftTripOrderDetails(IHostEnvironment environment) : ITripOrderDetails
{
    private static readonly TripOrderDetails Sample =
        new("Customer contact (sample)", "Pickup warehouse (sample)", "Delivery store (sample)");

    public Task<IReadOnlyDictionary<Guid, TripOrderDetails>> FindAsync(
        IReadOnlyCollection<Guid> orderIds, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<Guid, TripOrderDetails>>(environment.IsDevelopment()
            ? orderIds.Distinct().ToDictionary(id => id, _ => Sample)
            : new Dictionary<Guid, TripOrderDetails>());
}
