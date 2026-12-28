namespace FleetSync.Modules.Trips.Domain;

/// <summary>
/// A loading photo taken at cargo pickup (plan §4, DI-43): a reference to a file in the evidence store, never the bytes.
/// Created only through <see cref="ForPickup"/>, in the same save as the pickup step.
/// </summary>
internal sealed class TripPickupPhoto
{
    public const int MaxPhotos = 3;

    private TripPickupPhoto()
    {
    }

    public Guid Id { get; private set; }

    public Guid TripId { get; private set; }

    /// <summary>1-based order in which the driver uploaded it.</summary>
    public int Position { get; private set; }

    /// <summary>Where the evidence store keeps it; never sent to clients.</summary>
    public string StorageKey { get; private set; } = string.Empty;

    public string FileName { get; private set; } = string.Empty;

    public string ContentType { get; private set; } = string.Empty;

    public long SizeBytes { get; private set; }

    public DateTimeOffset UploadedAt { get; private set; }

    /// <summary>The rows for the photos stored with a trip's pickup, in upload order.</summary>
    public static IReadOnlyList<TripPickupPhoto> ForPickup(Trip trip, IReadOnlyList<EvidenceFile> files, DateTimeOffset now)
    {
        if (files.Count > MaxPhotos)
        {
            throw new ArgumentException($"At most {MaxPhotos} photos.", nameof(files));
        }

        return files.Select((file, index) => new TripPickupPhoto
        {
            Id = Guid.CreateVersion7(now),
            TripId = trip.Id,
            Position = index + 1,
            StorageKey = file.StorageKey,
            FileName = file.FileName,
            ContentType = file.ContentType,
            SizeBytes = file.SizeBytes,
            UploadedAt = now,
        }).ToList();
    }
}
