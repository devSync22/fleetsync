namespace FleetSync.Modules.Trips;

/// <summary>Settings from the "Trips" configuration section (trips-availability-plan.md §5).</summary>
internal sealed class TripsOptions
{
    public const string SectionName = "Trips";

    /// <summary>Time kept free after every trip before its vehicle and driver can start another.</summary>
    public int TurnaroundMinutes { get; set; } = 60;

    /// <summary>How many overlapping trips one mechanic can support (DI-09).</summary>
    public int MaxTripsPerMechanic { get; set; } = 3;

    /// <summary>
    /// The most an odometer reading may move in one step (vehicle's last reading → start, start → end). Catches an extra
    /// digit typed by mistake; Sri Lanka's longest road trip and back is well under this.
    /// </summary>
    public int MaxOdometerJumpKm { get; set; } = 2000;

    /// <summary>
    /// Development only: where the draft evidence store keeps delivery photos, relative to the API's content root
    /// (App_Data is gitignored). Outside Development there is no store yet (DI-44).
    /// </summary>
    public string EvidenceStoragePath { get; set; } = "App_Data/trip-evidence";

    /// <summary>Development only: seed trips for the dev driver account (driver@fleetsync.local).</summary>
    public bool SeedDevelopmentData { get; set; }
}
