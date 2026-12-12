namespace FleetSync.Modules.Trips.Application.ProofsOfDelivery;

/// <summary>
/// Where trip evidence files (delivery photos; later pickup photos, DI-43) are kept. The Documents module (Aravindi,
/// M10, DI-19) will own file storage; until it has a contract, <c>DraftTripEvidenceStore</c> stands in (DI-44).
/// Keys are opaque and never sent to clients.
/// </summary>
internal interface ITripEvidenceStore
{
    /// <summary>False where no real storage exists: callers answer 503 instead of pretending to keep a file.</summary>
    bool IsAvailable { get; }

    /// <summary>Saves the content under a new random key ending in <paramref name="extension"/> (".jpg").</summary>
    Task<string> SaveAsync(Stream content, string extension, CancellationToken cancellationToken);

    /// <summary>The file, or null when the key doesn't exist.</summary>
    Task<Stream?> OpenReadAsync(string storageKey, CancellationToken cancellationToken);

    /// <summary>Removes a file saved for a submission that then failed. Missing keys are ignored.</summary>
    Task DeleteAsync(string storageKey, CancellationToken cancellationToken);
}
