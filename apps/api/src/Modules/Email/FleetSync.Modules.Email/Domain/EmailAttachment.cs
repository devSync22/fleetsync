namespace FleetSync.Modules.Email.Domain;

/// <summary>
/// Metadata and spool reference for a file attached to an <see cref="EmailLog"/>
/// (<c>email."EmailAttachments"</c>, docs/design/email-module-plan.md §5.1).
/// Binary payloads live in the attachment spool or Documents module, never in PostgreSQL.
/// </summary>
internal sealed class EmailAttachment
{
    public const int ChecksumLength = 64;

    // Required by EF Core.
    private EmailAttachment()
    {
    }

    internal EmailAttachment(
        Guid emailLogId,
        int sortOrder,
        string fileName,
        string contentType,
        long sizeBytes,
        string sha256Checksum,
        Guid? documentId,
        string? storageKey,
        DateTimeOffset now)
    {
        if (emailLogId == Guid.Empty)
        {
            throw new ArgumentException("EmailLogId cannot be empty.", nameof(emailLogId));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(sortOrder);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentType);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(sizeBytes, 0);
        ArgumentException.ThrowIfNullOrWhiteSpace(sha256Checksum);

        var normalizedChecksum = sha256Checksum.Trim().ToLowerInvariant();
        if (normalizedChecksum.Length != ChecksumLength)
        {
            throw new ArgumentException($"SHA-256 checksum must be {ChecksumLength} hex characters.", nameof(sha256Checksum));
        }

        Id = Guid.CreateVersion7(now);
        EmailLogId = emailLogId;
        SortOrder = sortOrder;
        FileName = fileName.Trim();
        ContentType = contentType.Trim();
        SizeBytes = sizeBytes;
        Sha256Checksum = normalizedChecksum;
        DocumentId = documentId;
        StorageKey = string.IsNullOrWhiteSpace(storageKey) ? null : storageKey.Trim();
        CreatedAt = now;
    }

    public Guid Id { get; private set; }

    public Guid EmailLogId { get; private set; }

    public int SortOrder { get; private set; }

    public string FileName { get; private set; } = string.Empty;

    public string ContentType { get; private set; } = string.Empty;

    public long SizeBytes { get; private set; }

    public string Sha256Checksum { get; private set; } = string.Empty;

    /// <summary>Optional reference to the Documents module (M10); plain column with no cross-schema FK.</summary>
    public Guid? DocumentId { get; private set; }

    /// <summary>Temporary spool path/key while queued or retrying; cleared once sent or purged.</summary>
    public string? StorageKey { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public void ClearStorageKey() => StorageKey = null;
}
