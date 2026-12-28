using FleetSync.Modules.Email.Contracts;

namespace FleetSync.Modules.Email.Infrastructure.Delivery;

/// <summary>Attachment descriptor passed to an <see cref="IEmailTransport"/>.</summary>
internal sealed record EmailDispatchAttachment(
    string FileName,
    string ContentType,
    long SizeBytes,
    string? Sha256Checksum = null,
    ReadOnlyMemory<byte> Content = default,
    string? StorageKey = null);

/// <summary>
/// Rendered transactional email ready for transport delivery (To/Cc/Bcc, subject, text/HTML body, headers, attachments).
/// </summary>
internal sealed record EmailDispatchMessage(
    Guid EmailLogId,
    string FromAddress,
    string? FromName,
    string? ReplyToAddress,
    IReadOnlyList<EmailRecipient> To,
    IReadOnlyList<EmailRecipient>? Cc = null,
    IReadOnlyList<EmailRecipient>? Bcc = null,
    string Subject = "",
    string? TextBody = null,
    string? HtmlBody = null,
    IReadOnlyDictionary<string, string>? Headers = null,
    IReadOnlyList<EmailDispatchAttachment>? Attachments = null);
