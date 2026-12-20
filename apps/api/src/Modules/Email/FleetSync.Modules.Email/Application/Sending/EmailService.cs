using System.Security.Cryptography;
using System.Text.Json;
using FleetSync.Modules.Email.Application.Common;
using FleetSync.Modules.Email.Contracts;
using FleetSync.Modules.Email.Domain;
using FleetSync.Modules.Email.Infrastructure.Delivery;
using FleetSync.Modules.Email.Infrastructure.Persistence;
using FleetSync.Modules.Email.Infrastructure.Storage;
using FluentValidation;
using FluentValidation.Results;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace FleetSync.Modules.Email.Application.Sending;

/// <summary>
/// Public contract implementation (<see cref="IEmailService"/>) and internal HTTP send handler.
/// Validates requests against <see cref="EmailOptions.Limits"/>, deduplicates by <c>IdempotencyKey</c>,
/// spools attachments via <see cref="IAttachmentStorage"/>, and persists <see cref="EmailLog"/> as <c>Queued</c>
/// without blocking on SMTP/pickup transport I/O.
/// </summary>
internal sealed partial class EmailService(
    EmailDbContext db,
    IAttachmentStorage attachmentStorage,
    IEmailTemplateRenderer templateRenderer,
    IValidator<EmailMessageRequest> requestValidator,
    EmailDispatchSignal dispatchSignal,
    IOptions<EmailOptions> options,
    TimeProvider clock,
    ILogger<EmailService> logger) : IEmailService
{
    private readonly EmailOptions _options = options.Value;

    public async Task<EmailSendResult> SendAsync(EmailMessageRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var validation = await requestValidator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            throw new ValidationException(validation.Errors);
        }

        var result = await EnqueueValidatedAsync(request, cancellationToken);
        if (!result.IsSuccess)
        {
            throw new ValidationException(ToFailures(result.Error));
        }

        return result.Value;
    }

    public async Task<Result<EmailSendResult>> EnqueueAsync(
        EmailMessageRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var validation = await requestValidator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            return ToValidationError(validation);
        }

        return await EnqueueValidatedAsync(request, cancellationToken);
    }

    public async Task<EmailStatusSnapshot?> GetStatusAsync(Guid emailLogId, CancellationToken cancellationToken = default) =>
        await db.EmailLogs.AsNoTracking()
            .Where(e => e.Id == emailLogId)
            .Select(e => new EmailStatusSnapshot(
                e.Id,
                e.Status,
                e.AttemptCount,
                e.MaxAttempts,
                e.NextRetryAt,
                e.SentAt,
                e.LastErrorCode,
                e.LastErrorMessage))
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<bool> RetryAsync(Guid emailLogId, CancellationToken cancellationToken = default)
    {
        var log = await db.EmailLogs.SingleOrDefaultAsync(e => e.Id == emailLogId, cancellationToken);
        if (log is null || !log.CanRetry)
        {
            return false;
        }

        var now = clock.GetUtcNow();
        log.QueueManualRetry(now);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return false;
        }

        if (_options.WorkerEnabled)
        {
            dispatchSignal.Notify();
        }

        return true;
    }

    private async Task<Result<EmailSendResult>> EnqueueValidatedAsync(
        EmailMessageRequest request,
        CancellationToken cancellationToken)
    {
        var idempotencyKey = string.IsNullOrWhiteSpace(request.IdempotencyKey) ? null : request.IdempotencyKey.Trim();
        if (idempotencyKey is not null)
        {
            var existing = await db.EmailLogs.AsNoTracking()
                .Where(e => e.IdempotencyKey == idempotencyKey)
                .Select(e => new EmailSendResult(e.Id, e.Status, true))
                .SingleOrDefaultAsync(cancellationToken);

            if (existing is not null)
            {
                return existing;
            }
        }

        var (subject, textBody, htmlBody, renderError) = ResolveContent(request);
        if (renderError is not null)
        {
            return renderError;
        }

        var to = EmailValidationHelpers.DeduplicateRecipients(request.To);
        var cc = EmailValidationHelpers.DeduplicateRecipients(request.Cc);
        var bcc = EmailValidationHelpers.DeduplicateRecipients(request.Bcc);

        var now = clock.GetUtcNow();
        var log = EmailLog.Create(
            fromAddress: _options.FromAddress,
            fromName: _options.FromName,
            replyToAddress: string.IsNullOrWhiteSpace(request.ReplyTo) ? _options.ReplyToAddress : request.ReplyTo,
            toAddresses: to,
            ccAddresses: cc,
            bccAddresses: bcc,
            subject: subject,
            textBody: textBody,
            htmlBody: htmlBody,
            templateKey: request.TemplateKey,
            templateData: request.TemplateVariables,
            redactBodyInLog: request.RedactBodyInLog,
            sourceModule: request.SourceModule,
            correlationType: request.CorrelationType,
            correlationId: request.CorrelationId,
            requestedByUserId: request.RequestedByUserId,
            idempotencyKey: idempotencyKey,
            maxAttempts: _options.Retry.MaxAttempts,
            now: now);

        var spooledKeys = new List<string>();
        try
        {
            if (request.Attachments is { Count: > 0 })
            {
                foreach (var input in request.Attachments)
                {
                    var sanitizedName = EmailAttachmentRules.SanitizeFileName(input.FileName);
                    var contentType = input.ContentType.Trim();
                    var checksum = Convert.ToHexStringLower(SHA256.HashData(input.Content.Span));

                    await using var stream = new MemoryStream(input.Content.ToArray(), writable: false);
                    var storageKey = await attachmentStorage.SaveAsync(stream, cancellationToken);
                    spooledKeys.Add(storageKey);

                    log.AddAttachment(
                        sanitizedName,
                        contentType,
                        input.Content.Length,
                        checksum,
                        input.DocumentId,
                        storageKey,
                        now);
                }
            }

            db.EmailLogs.Add(log);
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (idempotencyKey is not null && IsUniqueViolation(ex))
        {
            await CleanupSpooledFilesAsync(spooledKeys);

            var existing = await db.EmailLogs.AsNoTracking()
                .Where(e => e.IdempotencyKey == idempotencyKey)
                .Select(e => new EmailSendResult(e.Id, e.Status, true))
                .SingleOrDefaultAsync(cancellationToken);

            if (existing is not null)
            {
                return existing;
            }

            throw;
        }
        catch
        {
            await CleanupSpooledFilesAsync(spooledKeys);
            throw;
        }

        if (request.RedactBodyInLog)
        {
            dispatchSignal.StoreRedactedPayload(log.Id, textBody, htmlBody);
        }

        if (_options.WorkerEnabled)
        {
            dispatchSignal.Notify();
        }

        LogQueued(log.Id, log.SourceModule, to.Count, log.Attachments.Count);
        return new EmailSendResult(log.Id, log.Status, Deduplicated: false);
    }

    private (string Subject, string? TextBody, string? HtmlBody, EmailError? Error) ResolveContent(EmailMessageRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.TemplateKey))
        {
            return (request.Subject!.Trim(), request.TextBody, request.HtmlBody, null);
        }

        if (!templateRenderer.TryRender(request.TemplateKey, request.TemplateVariables, out var rendered))
        {
            return (string.Empty, null, null, EmailErrors.Validation("templateKey", "Unknown email template key."));
        }

        var subject = string.IsNullOrWhiteSpace(request.Subject) ? rendered.Subject : request.Subject.Trim();
        if (subject.Length > 300)
        {
            return (string.Empty, null, null, EmailErrors.Validation("subject", "Subject cannot exceed 300 characters."));
        }

        var textBody = request.TextBody ?? rendered.TextBody;
        var htmlBody = request.HtmlBody ?? rendered.HtmlBody;
        return (subject, textBody, htmlBody, null);
    }

    private async Task CleanupSpooledFilesAsync(IReadOnlyList<string> spooledKeys)
    {
        foreach (var key in spooledKeys)
        {
            try
            {
                await attachmentStorage.DeleteAsync(key, CancellationToken.None);
            }
            catch (Exception ex)
            {
                LogSpoolCleanupFailed(ex, key);
            }
        }
    }

    private static bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };

    private static EmailError ToValidationError(ValidationResult validation)
    {
        var errors = validation.Errors
            .GroupBy(e => string.Join('.', e.PropertyName.Split('.').Select(JsonNamingPolicy.CamelCase.ConvertName)))
            .ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).Distinct().ToArray());
        return EmailErrors.Validation(errors);
    }

    private static List<ValidationFailure> ToFailures(EmailError error)
    {
        if (error.FieldErrors is { Count: > 0 })
        {
            return error.FieldErrors
                .SelectMany(kvp => kvp.Value.Select(msg => new ValidationFailure(kvp.Key, msg)))
                .ToList();
        }

        return [new ValidationFailure(string.Empty, error.Detail)];
    }

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "Queued email {EmailLogId} from {SourceModule} for {RecipientCount} To recipient(s) with {AttachmentCount} attachment(s).")]
    private partial void LogQueued(Guid emailLogId, string sourceModule, int recipientCount, int attachmentCount);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Failed to delete temporary attachment spool file {StorageKey} after enqueue rollback.")]
    private partial void LogSpoolCleanupFailed(Exception exception, string storageKey);
}
