namespace FleetSync.Modules.Trips.Contracts;

/// <summary>
/// How other modules read a trip's proof of delivery (KAN-315), e.g. the completion email, the customer's order page or
/// reports. Read-only; evidence files stay behind the Trips endpoints, so no storage keys or URLs are exposed.
/// </summary>
public interface ITripProofOfDelivery
{
    /// <summary>The trip's proof of delivery, or null when it has none yet ("has this trip got POD?").</summary>
    Task<ProofOfDeliverySummary?> FindAsync(Guid tripId, CancellationToken cancellationToken = default);
}

/// <param name="CargoCondition">"all-received", "some-missing" or "damaged".</param>
public sealed record ProofOfDeliverySummary(
    Guid TripId,
    string TripNumber,
    string RecipientName,
    string CargoCondition,
    string? Notes,
    int PhotoCount,
    bool HasSignature,
    DateTimeOffset SubmittedAt,
    Guid SubmittedByUserId);
