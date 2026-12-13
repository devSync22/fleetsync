namespace FleetSync.Application.Drafts;

/// <summary>
/// The "Drafts" configuration section: stand-ins for contracts other modules haven't published yet (DI-39, DI-40,
/// DI-44). Off by default; appsettings.Development.json turns it on, and a hosted demo can turn it on with
/// <c>Drafts__Enabled=true</c>. When off, the draft sources answer "unknown" (null fields) or 503, never sample data.
/// The host binds it once; modules read <c>IOptions&lt;DraftsOptions&gt;</c>.
/// </summary>
public sealed class DraftsOptions
{
    public const string SectionName = "Drafts";

    /// <summary>
    /// The seeded test accounts' email domain (Auth's <c>DevTestAccounts:EmailDomain</c> default). Sample data is only
    /// ever shown to these accounts, never to real users.
    /// </summary>
    public const string SampleAccountEmailDomain = "fleetsync.local";

    public bool Enabled { get; set; }

    /// <summary>
    /// Where the draft evidence store keeps delivery photos: relative to the API's content root (App_Data is gitignored)
    /// or absolute, e.g. <c>/app/data/evidence</c> on a Docker volume.
    /// </summary>
    public string EvidencePath { get; set; } = "App_Data/trip-evidence";

    /// <summary>True for a seeded test account (<c>…@fleetsync.local</c>), the only accounts that get sample data.</summary>
    public static bool IsSampleAccount(string? email) =>
        email is not null && email.EndsWith("@" + SampleAccountEmailDomain, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// One draft a module registers (<c>services.AddSingleton(new ActiveDraft(...))</c>), so the host can list them in its
/// startup warning when <see cref="DraftsOptions.Enabled"/> is on.
/// </summary>
/// <param name="Name">What the draft does, e.g. "Trips: sample driver licence and address".</param>
/// <param name="ReplacedBy">What replaces it and the issue that tracks it, e.g. "driver-profile contract, KAN-301 (DI-39)".</param>
public sealed record ActiveDraft(string Name, string ReplacedBy);
