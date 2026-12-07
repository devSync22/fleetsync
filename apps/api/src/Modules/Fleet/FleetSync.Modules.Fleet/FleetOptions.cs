namespace FleetSync.Modules.Fleet;

/// <summary>Settings from the "Fleet" configuration section.</summary>
internal sealed class FleetOptions
{
    public const string SectionName = "Fleet";

    /// <summary>
    /// Development only: fill an empty <c>fleet</c> schema with the vehicles the web mocks show.
    /// Ignored outside the Development environment.
    /// </summary>
    public bool SeedDevelopmentData { get; set; }
}
