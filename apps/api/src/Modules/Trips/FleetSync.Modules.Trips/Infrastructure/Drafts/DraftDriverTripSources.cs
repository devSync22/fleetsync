using FleetSync.Application.Drafts;
using FleetSync.Modules.Auth.Contracts;
using FleetSync.Modules.Trips.Application.DriverTrips;
using FleetSync.Modules.Trips.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace FleetSync.Modules.Trips.Infrastructure.Drafts;

// Never fake data for real users: with Drafts:Enabled off, or for anyone but the seeded test accounts and their sample
// trips, these return "unknown" and the app shows "Not available yet". Sample values are labelled so nobody mistakes
// them for real records.

/// <summary>
/// shortcut: draft of the driver profile details (licence number, address, member since, last sign-in) — replace with
/// the driver-profile contract from Driver &amp; Vehicle Availability (KAN-301, Thamod; the account fields live in
/// Auth, Prasad) when it is merged. DI-39.
/// </summary>
internal sealed class DraftDriverProfileDetails(IOptions<DraftsOptions> drafts, IStaffDirectory staff) : IDriverProfileDetails
{
    internal static readonly DriverProfileDetails Sample = new("SAMPLE-B3318772", "Kadawatha (sample)", null, null);

    public async Task<DriverProfileDetails> FindAsync(Guid driverUserId, CancellationToken cancellationToken)
    {
        if (!drafts.Value.Enabled)
        {
            return DriverProfileDetails.Unknown;
        }

        var driver = await staff.FindDriverAsync(driverUserId, cancellationToken);
        return DraftsOptions.IsSampleAccount(driver?.Email) ? Sample : DriverProfileDetails.Unknown;
    }
}

/// <summary>
/// shortcut: draft of the order details a trip doesn't copy (customer contact, place names) — replace with an
/// Orders.Contracts lookup from the trip ↔ order integration (KAN-294, Thamod; place names need the DI-36 Orders
/// migration) when it is merged. DI-40.
/// </summary>
internal sealed class DraftTripOrderDetails(IOptions<DraftsOptions> drafts, TripsDbContext db) : ITripOrderDetails
{
    internal static readonly TripOrderDetails Sample =
        new("SAMPLE contact", "SAMPLE pickup warehouse", "SAMPLE delivery store");

    public async Task<IReadOnlyDictionary<Guid, TripOrderDetails>> FindAsync(
        IReadOnlyCollection<Guid> orderIds, CancellationToken cancellationToken)
    {
        if (!drafts.Value.Enabled || orderIds.Count == 0)
        {
            return new Dictionary<Guid, TripOrderDetails>();
        }

        // Only the dev seeder's sample trips (ORD-SAMPLE-*, for the seeded driver): a real order never gets a sample.
        var sampleOrderIds = await db.Trips.AsNoTracking()
            .Where(t => orderIds.Contains(t.OrderId) && t.OrderNumber.StartsWith(DriverTripSteps.SampleOrderPrefix))
            .Select(t => t.OrderId)
            .Distinct()
            .ToListAsync(cancellationToken);
        return sampleOrderIds.ToDictionary(id => id, _ => Sample);
    }
}
