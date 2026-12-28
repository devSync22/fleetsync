namespace FleetSync.Modules.Email.Contracts;

public sealed record EmailRecipient(string Email, string? DisplayName = null);

public sealed record EmailAttachmentInput(
    string FileName,
    string ContentType,
    ReadOnlyMemory<byte> Content = default,
    Guid? DocumentId = null);

public sealed record EmailMessageRequest(
    IReadOnlyList<EmailRecipient> To,
    string? Subject = null,
    string? TextBody = null,
    string? HtmlBody = null,
    IReadOnlyList<EmailRecipient>? Cc = null,
    IReadOnlyList<EmailRecipient>? Bcc = null,
    IReadOnlyList<EmailAttachmentInput>? Attachments = null,
    string? TemplateKey = null,
    IReadOnlyDictionary<string, string>? TemplateVariables = null,
    string? ReplyTo = null,
    string SourceModule = "Email",
    string? CorrelationType = null,
    string? CorrelationId = null,
    Guid? RequestedByUserId = null,
    string? IdempotencyKey = null,
    bool RedactBodyInLog = false);

public sealed record EmailSendResult(Guid EmailLogId, EmailDeliveryStatus Status, bool Deduplicated = false);

public sealed record EmailStatusSnapshot(
    Guid EmailLogId,
    EmailDeliveryStatus Status,
    int AttemptCount,
    int MaxAttempts,
    DateTimeOffset? NextRetryAt,
    DateTimeOffset? SentAt,
    string? LastErrorCode,
    string? LastErrorMessage);

// Serialized as kebab-case strings by the host's JSON options ("queued", "sending", ...).
public enum EmailDeliveryStatus
{
    Queued,
    Sending,
    Retrying,
    Sent,
    Failed,
    Cancelled,
}
