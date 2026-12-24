using FleetSync.Modules.Email.Contracts;

namespace FleetSync.Modules.Email.Domain;

/// <summary>
/// Durable transactional email delivery log and outbox record (<c>email."EmailLogs"</c>,
/// docs/design/email-module-plan.md §5–§6). All state transitions go through methods here;
/// concurrent workers and manual retries are guarded by the PostgreSQL <c>xmin</c> <see cref="Version"/>.
/// </summary>
internal sealed class EmailLog
{
    public const int DefaultMaxAttempts = 4;
    public const int MaxErrorCodeLength = 80;
    public const int MaxErrorMessageLength = 1000;

    private readonly List<EmailAttachment> _attachments = [];

    // Required by EF Core.
    private EmailLog()
    {
    }

    public Guid Id { get; private set; }

    public string FromAddress { get; private set; } = string.Empty;

    public string? FromName { get; private set; }

    public string? ReplyToAddress { get; private set; }

    public IReadOnlyList<EmailRecipient> ToAddresses { get; private set; } = [];

    public IReadOnlyList<EmailRecipient> CcAddresses { get; private set; } = [];

    public IReadOnlyList<EmailRecipient> BccAddresses { get; private set; } = [];

    public string Subject { get; private set; } = string.Empty;

    /// <summary>Plain-text body (<c>null</c> when <see cref="IsBodyRedacted"/> is <c>true</c>).</summary>
    public string? TextBody { get; private set; }

    /// <summary>HTML body (<c>null</c> when <see cref="IsBodyRedacted"/> is <c>true</c>).</summary>
    public string? HtmlBody { get; private set; }

    public string? TemplateKey { get; private set; }

    /// <summary>Sanitized template variables (<c>null</c> when <see cref="IsBodyRedacted"/> is <c>true</c>).</summary>
    public IReadOnlyDictionary<string, string>? TemplateData { get; private set; }

    /// <summary>True for sensitive token emails (verify, reset, activation) so secrets are never stored at rest.</summary>
    public bool IsBodyRedacted { get; private set; }

    public string SourceModule { get; private set; } = string.Empty;

    public string? CorrelationType { get; private set; }

    public string? CorrelationId { get; private set; }

    /// <summary>The identity user id if triggered by a user action; plain column with no cross-schema FK.</summary>
    public Guid? RequestedByUserId { get; private set; }

    public string? IdempotencyKey { get; private set; }

    public EmailDeliveryStatus Status { get; private set; }

    public int AttemptCount { get; private set; }

    public int MaxAttempts { get; private set; } = DefaultMaxAttempts;

    public DateTimeOffset? NextRetryAt { get; private set; }

    public DateTimeOffset? LastAttemptAt { get; private set; }

    public DateTimeOffset? SentAt { get; private set; }

    public string? ProviderMessageId { get; private set; }

    public string? LastErrorCode { get; private set; }

    public string? LastErrorMessage { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>PostgreSQL xmin concurrency token so two dispatch workers or retries cannot claim the same row.</summary>
    public uint Version { get; private set; }

    public IReadOnlyList<EmailAttachment> Attachments => _attachments;

    public bool CanRetry => Status is EmailDeliveryStatus.Failed or EmailDeliveryStatus.Cancelled;

    public bool CanCancel => Status is EmailDeliveryStatus.Queued or EmailDeliveryStatus.Retrying;

    public static EmailLog Create(
        string fromAddress,
        string? fromName,
        string? replyToAddress,
        IReadOnlyList<EmailRecipient> toAddresses,
        IReadOnlyList<EmailRecipient>? ccAddresses,
        IReadOnlyList<EmailRecipient>? bccAddresses,
        string subject,
        string? textBody,
        string? htmlBody,
        string? templateKey,
        IReadOnlyDictionary<string, string>? templateData,
        bool redactBodyInLog,
        string sourceModule,
        string? correlationType,
        string? correlationId,
        Guid? requestedByUserId,
        string? idempotencyKey,
        int maxAttempts,
        DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fromAddress);
        ArgumentNullException.ThrowIfNull(toAddresses);
        if (toAddresses.Count == 0)
        {
            throw new ArgumentException("At least one To recipient is required.", nameof(toAddresses));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(subject);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceModule);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxAttempts, 1);

        return new EmailLog
        {
            Id = Guid.CreateVersion7(now),
            FromAddress = fromAddress.Trim(),
            FromName = Clean(fromName),
            ReplyToAddress = Clean(replyToAddress),
            ToAddresses = [.. toAddresses],
            CcAddresses = ccAddresses is { Count: > 0 } ? [.. ccAddresses] : [],
            BccAddresses = bccAddresses is { Count: > 0 } ? [.. bccAddresses] : [],
            Subject = subject.Trim(),
            TextBody = redactBodyInLog ? null : textBody,
            HtmlBody = redactBodyInLog ? null : htmlBody,
            TemplateKey = Clean(templateKey),
            TemplateData = redactBodyInLog || templateData is null
                ? null
                : new Dictionary<string, string>(templateData),
            IsBodyRedacted = redactBodyInLog,
            SourceModule = sourceModule.Trim(),
            CorrelationType = Clean(correlationType),
            CorrelationId = Clean(correlationId),
            RequestedByUserId = requestedByUserId,
            IdempotencyKey = Clean(idempotencyKey),
            Status = EmailDeliveryStatus.Queued,
            AttemptCount = 0,
            MaxAttempts = maxAttempts,
            NextRetryAt = now,
            CreatedAt = now,
            UpdatedAt = now,
        };
    }

    public EmailAttachment AddAttachment(
        string fileName,
        string contentType,
        long sizeBytes,
        string sha256Checksum,
        Guid? documentId,
        string? storageKey,
        DateTimeOffset now)
    {
        var attachment = new EmailAttachment(
            Id,
            _attachments.Count,
            fileName,
            contentType,
            sizeBytes,
            sha256Checksum,
            documentId,
            storageKey,
            now);

        _attachments.Add(attachment);
        return attachment;
    }

    public void ClaimForSending(DateTimeOffset now)
    {
        if (Status is not (EmailDeliveryStatus.Queued or EmailDeliveryStatus.Retrying))
        {
            throw new InvalidOperationException($"Email {Id} is {Status} and cannot be claimed for sending.");
        }

        AttemptCount += 1;
        Status = EmailDeliveryStatus.Sending;
        LastAttemptAt = now;
        NextRetryAt = null;
        UpdatedAt = now;
    }

    public void RecoverStaleSending(DateTimeOffset nextRetryAt, DateTimeOffset now)
    {
        if (Status != EmailDeliveryStatus.Sending)
        {
            throw new InvalidOperationException($"Email {Id} is {Status} and is not stale in Sending.");
        }

        LastErrorCode = "email.worker_timeout";
        LastErrorMessage = "Dispatch attempt timed out before completion.";

        if (AttemptCount < MaxAttempts)
        {
            Status = EmailDeliveryStatus.Retrying;
            NextRetryAt = nextRetryAt;
        }
        else
        {
            Status = EmailDeliveryStatus.Failed;
            NextRetryAt = null;
        }

        UpdatedAt = now;
    }

    public void MarkSent(string? providerMessageId, DateTimeOffset now)
    {
        if (Status != EmailDeliveryStatus.Sending)
        {
            throw new InvalidOperationException($"Email {Id} is {Status} and cannot be marked sent.");
        }

        Status = EmailDeliveryStatus.Sent;
        SentAt = now;
        ProviderMessageId = Clean(providerMessageId);
        NextRetryAt = null;
        LastErrorCode = null;
        LastErrorMessage = null;
        UpdatedAt = now;
    }

    public void RecordFailure(
        string? errorCode,
        string? errorMessage,
        bool isTransient,
        DateTimeOffset nextRetryAt,
        DateTimeOffset now)
    {
        if (Status != EmailDeliveryStatus.Sending)
        {
            throw new InvalidOperationException($"Email {Id} is {Status} and cannot record a send failure.");
        }

        LastErrorCode = Truncate(Clean(errorCode), MaxErrorCodeLength);
        LastErrorMessage = Truncate(Clean(errorMessage), MaxErrorMessageLength);

        if (isTransient && AttemptCount < MaxAttempts)
        {
            Status = EmailDeliveryStatus.Retrying;
            NextRetryAt = nextRetryAt;
        }
        else
        {
            Status = EmailDeliveryStatus.Failed;
            NextRetryAt = null;
        }

        UpdatedAt = now;
    }

    public void QueueManualRetry(DateTimeOffset now)
    {
        if (!CanRetry)
        {
            throw new InvalidOperationException($"Email {Id} is {Status} and cannot be retried.");
        }

        if (AttemptCount >= MaxAttempts)
        {
            MaxAttempts = AttemptCount + 1;
        }

        Status = EmailDeliveryStatus.Queued;
        NextRetryAt = now;
        LastErrorCode = null;
        LastErrorMessage = null;
        UpdatedAt = now;
    }

    public void Cancel(DateTimeOffset now)
    {
        if (!CanCancel)
        {
            throw new InvalidOperationException($"Email {Id} is {Status} and cannot be cancelled.");
        }

        Status = EmailDeliveryStatus.Cancelled;
        NextRetryAt = null;
        UpdatedAt = now;
    }

    private static string? Clean(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? Truncate(string? value, int maxLength) =>
        value is null || value.Length <= maxLength ? value : value[..maxLength];
}
