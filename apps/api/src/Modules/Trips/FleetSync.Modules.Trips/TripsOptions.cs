namespace FleetSync.Modules.Trips;

/// <summary>Settings from the "Trips" configuration section (trips-availability-plan.md §5).</summary>
internal sealed class TripsOptions
{
    public const string SectionName = "Trips";

    /// <summary>Time kept free after every trip before its vehicle and driver can start another.</summary>
    public int TurnaroundMinutes { get; set; } = 60;

    /// <summary>How many overlapping trips one mechanic can support (DI-09).</summary>
    public int MaxTripsPerMechanic { get; set; } = 3;

    /// <summary>Development only: seed trips for the dev driver account (driver@fleetsync.local).</summary>
    public bool SeedDevelopmentData { get; set; }
}
