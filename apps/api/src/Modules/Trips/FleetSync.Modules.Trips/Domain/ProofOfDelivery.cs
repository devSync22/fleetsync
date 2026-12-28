namespace FleetSync.Modules.Trips.Domain;

/// <summary>
/// The driver's proof of delivery for one trip (PROOF_OF_DELIVERY, DI-35; driver plan §4). Created only through
/// <see cref="Submit"/>, which also moves the trip to stage <see cref="TripStage.Delivered"/>. Never edited.
/// </summary>
internal sealed class ProofOfDelivery
{
    public const int MaxPhotos = 3;

    private readonly List<ProofOfDeliveryPhoto> _photos = [];

    private ProofOfDelivery()
    {
    }

    public Guid Id { get; private set; }

    /// <summary>One per trip (unique index).</summary>
    public Guid TripId { get; private set; }

    public string RecipientName { get; private set; } = string.Empty;

    public DeliveredCargoCondition CargoCondition { get; private set; }

    public string? Notes { get; private set; }

    /// <summary>The receiver's strokes as drawn on the pad (DI-35: vector JSON, never an uploaded image).</summary>
    public DeliverySignature? Signature { get; private set; }

    /// <summary>Server time; the phone's clock isn't trusted (plan §4).</summary>
    public DateTimeOffset SubmittedAt { get; private set; }

    public Guid SubmittedByUserId { get; private set; }

    public IReadOnlyList<ProofOfDeliveryPhoto> Photos => _photos;

    /// <summary>The driver submits the proof of delivery; the trip records the delivery in the same save.</summary>
    public static ProofOfDelivery Submit(
        Trip trip,
        Guid driverUserId,
        string recipientName,
        DeliveredCargoCondition condition,
        string? notes,
        DeliverySignature? signature,
        IReadOnlyList<EvidenceFile> photos,
        DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(recipientName);
        if (photos.Count > MaxPhotos)
        {
            throw new ArgumentException($"At most {MaxPhotos} photos.", nameof(photos));
        }

        trip.RecordDelivery(driverUserId, now);

        var pod = new ProofOfDelivery
        {
            Id = Guid.CreateVersion7(now),
            TripId = trip.Id,
            RecipientName = recipientName.Trim(),
            CargoCondition = condition,
            Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim(),
            Signature = signature,
            SubmittedAt = now,
            SubmittedByUserId = driverUserId,
        };
        pod._photos.AddRange(photos.Select((p, i) => new ProofOfDeliveryPhoto(pod.Id, i + 1, p, now)));
        return pod;
    }
}

/// <summary>A delivery photo: a reference to a file in the evidence store, never the bytes.</summary>
internal sealed class ProofOfDeliveryPhoto
{
    private ProofOfDeliveryPhoto()
    {
    }

    internal ProofOfDeliveryPhoto(Guid proofOfDeliveryId, int position, EvidenceFile file, DateTimeOffset now)
    {
        Id = Guid.CreateVersion7(now);
        ProofOfDeliveryId = proofOfDeliveryId;
        Position = position;
        StorageKey = file.StorageKey;
        FileName = file.FileName;
        ContentType = file.ContentType;
        SizeBytes = file.SizeBytes;
    }

    public Guid Id { get; private set; }

    public Guid ProofOfDeliveryId { get; private set; }

    /// <summary>1-based order in which the driver uploaded it; photos are shown in this order.</summary>
    public int Position { get; private set; }

    /// <summary>Where the evidence store keeps it; never sent to clients.</summary>
    public string StorageKey { get; private set; } = string.Empty;

    public string FileName { get; private set; } = string.Empty;

    public string ContentType { get; private set; } = string.Empty;

    public long SizeBytes { get; private set; }
}

/// <summary>A file already saved in the evidence store.</summary>
internal sealed record EvidenceFile(string StorageKey, string FileName, string ContentType, long SizeBytes);

/// <summary>The receiver's signature: one SVG path per stroke, in pad coordinates (the app's PodSignature).</summary>
internal sealed record DeliverySignature
{
    public required List<string> Paths { get; init; }

    public required int PadWidth { get; init; }

    public required int PadHeight { get; init; }

    public required DateTimeOffset SignedAt { get; init; }
}
