namespace FleetSync.Modules.Email.Contracts;

/// <summary>
/// Public contract of the Email Management module (ADR-0002, KAN-355).
/// Enqueues transactional emails into PostgreSQL (email."EmailLogs") for asynchronous SMTP
/// delivery with retries. Validation failures throw/return validation errors; SMTP delivery
/// failures are recorded on the log and retried asynchronously without failing the caller.
/// </summary>
public interface IEmailService
{
    Task<EmailSendResult> SendAsync(EmailMessageRequest request, CancellationToken cancellationToken = default);

    Task<EmailStatusSnapshot?> GetStatusAsync(Guid emailLogId, CancellationToken cancellationToken = default);

    Task<bool> RetryAsync(Guid emailLogId, CancellationToken cancellationToken = default);
}
