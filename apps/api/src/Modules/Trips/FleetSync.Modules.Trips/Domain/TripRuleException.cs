namespace FleetSync.Modules.Trips.Domain;

/// <summary>
/// A trip rule was broken: a step out of order, a cancelled trip, cancelling after cargo pickup (DI-06)…
/// Services check the rule first and return the matching error; this is the domain's last line of defence.
/// </summary>
internal sealed class TripRuleException(string code, string tripNumber, TripStatus status, string message)
    : InvalidOperationException(message)
{
    /// <summary>One of <see cref="TripErrorCodes"/>.</summary>
    public string Code { get; } = code;

    public string TripNumber { get; } = tripNumber;

    public TripStatus Status { get; } = status;
}

/// <summary>The Trips module's error codes (trips-availability-plan.md §7, driver plan §5).</summary>
internal static class TripErrorCodes
{
    public const string NotFound = "trips.not_found";

    /// <summary>A coordinator action the trip's status doesn't allow.</summary>
    public const string InvalidTransition = "trips.invalid_transition";

    /// <summary>A driver step out of order.</summary>
    public const string InvalidStep = "trips.invalid_step";

    /// <summary>Any driver step after the coordinator cancelled.</summary>
    public const string Cancelled = "trips.cancelled";

    /// <summary>Cancelling after the driver picked up the cargo (DI-06).</summary>
    public const string CargoPickedUp = "trips.cargo_picked_up";

    /// <summary>Start on a trip scheduled for another (Sri Lankan) day.</summary>
    public const string NotToday = "trips.not_today";

    /// <summary>The starting reading is below the vehicle's last one.</summary>
    public const string OdometerBelowLast = "trips.odometer_below_last";

    public const string OdometerNotAboveStart = "trips.odometer_not_above_start";

    /// <summary>A reading further from the previous one than <c>Trips:MaxOdometerJumpKm</c>: most likely a typo.</summary>
    public const string OdometerJumpTooLarge = "trips.odometer_jump_too_large";

    public const string ConcurrentChange = "trips.concurrent_change";

    /// <summary>Complete before the proof of delivery was submitted (KAN-318).</summary>
    public const string ProofOfDeliveryRequired = "trips.pod_required";

    /// <summary>A second proof of delivery for the same trip.</summary>
    public const string ProofOfDeliveryExists = "trips.proof_of_delivery_exists";

    public const string ProofOfDeliveryNotFound = "trips.proof_of_delivery_not_found";

    /// <summary>A delivery photo that isn't JPEG, PNG or WebP by content, is too large, or one too many.</summary>
    public const string InvalidPhoto = "trips.invalid_photo";

    /// <summary>No evidence file storage in this environment (only the Development draft exists, DI-44).</summary>
    public const string StorageUnavailable = "trips.storage_unavailable";
}
