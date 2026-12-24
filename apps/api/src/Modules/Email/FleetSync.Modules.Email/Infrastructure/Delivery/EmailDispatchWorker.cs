using FleetSync.Modules.Email.Contracts;
using FleetSync.Modules.Email.Domain;
using FleetSync.Modules.Email.Infrastructure.Persistence;
using FleetSync.Modules.Email.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace FleetSync.Modules.Email.Infrastructure.Delivery;

/// <summary>
/// Background outbox dispatcher and retry worker (<c>email."EmailLogs"</c>, docs/design/email-module-plan.md §6).
/// Polls on a <see cref="PeriodicTimer"/> and wakes on <see cref="EmailDispatchSignal"/>, claiming rows
/// with PostgreSQL <c>xmin</c> optimistic concurrency inside per-item DI scopes.
/// </summary>
internal sealed partial class EmailDispatchWorker(
    IServiceScopeFactory scopeFactory,
    EmailDispatchSignal dispatchSignal,
    IOptions<EmailOptions> options,
    TimeProvider clock,
    ILogger<EmailDispatchWorker> logger) : BackgroundService
{
    private const long MaxRetryDelaySeconds = 3600;

    private readonly EmailOptions _options = options.Value;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.WorkerEnabled)
        {
            LogWorkerDisabled();
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(_options.Retry.PollIntervalSeconds));
        Task<bool>? timerTask = null;
        Task<bool>? signalTask = null;

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                await RunSafeCycleAsync(stoppingToken);

                timerTask ??= timer.WaitForNextTickAsync(stoppingToken).AsTask();
                signalTask ??= dispatchSignal.WaitToReadAsync(stoppingToken).AsTask();

                var completed = await Task.WhenAny(timerTask, signalTask);
                if (completed == timerTask)
                {
                    await timerTask;
                    timerTask = null;
                }
                else
                {
                    await signalTask;
                    dispatchSignal.TryConsume();
                    signalTask = null;
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Host is shutting down gracefully.
        }
    }

    internal async Task<int> ProcessDueBatchAsync(CancellationToken cancellationToken)
    {
        await RecoverStaleSendingAsync(cancellationToken);

        var now = clock.GetUtcNow();
        List<Guid> candidateIds;

        await using (var queryScope = scopeFactory.CreateAsyncScope())
        {
            var db = queryScope.ServiceProvider.GetRequiredService<EmailDbContext>();
            candidateIds = await db.EmailLogs.AsNoTracking()
                .Where(e =>
                    e.Status == EmailDeliveryStatus.Queued
                    || (e.Status == EmailDeliveryStatus.Retrying && (e.NextRetryAt == null || e.NextRetryAt <= now)))
                .OrderBy(e => e.NextRetryAt ?? e.CreatedAt)
                .ThenBy(e => e.CreatedAt)
                .Select(e => e.Id)
                .Take(_options.Retry.BatchSize)
                .ToListAsync(cancellationToken);
        }

        var processed = 0;
        foreach (var emailLogId in candidateIds)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (await ProcessSingleAsync(emailLogId, cancellationToken))
            {
                processed++;
            }
        }

        return processed;
    }

    internal static TimeSpan ComputeRetryDelay(int attemptCount, int baseDelaySeconds)
    {
        var exponent = Math.Clamp(attemptCount - 1, 0, 10);
        var rawSeconds = baseDelaySeconds * (1L << (2 * exponent));
        var cappedSeconds = Math.Min(rawSeconds, MaxRetryDelaySeconds);
        var jitterUpper = Math.Max(1, (int)Math.Min(cappedSeconds / 5, 30));
        var jitterSeconds = Random.Shared.Next(0, jitterUpper + 1);
        return TimeSpan.FromSeconds(cappedSeconds + jitterSeconds);
    }

    private async Task RunSafeCycleAsync(CancellationToken stoppingToken)
    {
        try
        {
            await ProcessDueBatchAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogCycleFailed(ex);
        }
    }

    private async Task RecoverStaleSendingAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var staleThreshold = TimeSpan.FromSeconds(Math.Max(60, _options.Smtp.TimeoutSeconds * 2));
        var staleCutoff = now - staleThreshold;

        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<EmailDbContext>();

        var staleLogs = await db.EmailLogs
            .Where(e =>
                e.Status == EmailDeliveryStatus.Sending
                && e.LastAttemptAt != null
                && e.LastAttemptAt <= staleCutoff)
            .OrderBy(e => e.LastAttemptAt)
            .Take(_options.Retry.BatchSize)
            .ToListAsync(cancellationToken);

        if (staleLogs.Count == 0)
        {
            return;
        }

        foreach (var log in staleLogs)
        {
            var delay = ComputeRetryDelay(log.AttemptCount, _options.Retry.BaseDelaySeconds);
            log.RecoverStaleSending(now + delay, now);
            if (log.Status == EmailDeliveryStatus.Failed)
            {
                dispatchSignal.RemoveRedactedPayload(log.Id);
            }
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
            LogRecoveredStale(staleLogs.Count);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Another worker or operator already updated one of the rows; next poll will handle any remaining stale rows.
        }
    }

    private async Task<bool> ProcessSingleAsync(Guid emailLogId, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<EmailDbContext>();
        var transport = scope.ServiceProvider.GetRequiredService<IEmailTransport>();
        var attachmentStorage = scope.ServiceProvider.GetRequiredService<IAttachmentStorage>();

        var log = await db.EmailLogs
            .Include(e => e.Attachments.OrderBy(a => a.SortOrder))
            .SingleOrDefaultAsync(e => e.Id == emailLogId, cancellationToken);

        var claimTime = clock.GetUtcNow();
        if (log is null || !IsEligibleToClaim(log, claimTime))
        {
            return false;
        }

        log.ClaimForSending(claimTime);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return false;
        }

        string? textBody;
        string? htmlBody;
        if (log.IsBodyRedacted)
        {
            if (!dispatchSignal.TryGetRedactedPayload(log.Id, out var transientPayload) || transientPayload is null)
            {
                var failureTime = clock.GetUtcNow();
                log.RecordFailure(
                    "email.redacted_payload_unavailable",
                    "Redacted email body is no longer available in memory after process restart.",
                    isTransient: false,
                    failureTime,
                    failureTime);

                await TrySaveOutcomeAsync(db, cancellationToken);
                LogDispatchFailed(log.Id, log.Status, log.AttemptCount, log.MaxAttempts, "email.redacted_payload_unavailable");
                return true;
            }

            textBody = transientPayload.TextBody;
            htmlBody = transientPayload.HtmlBody;
        }
        else
        {
            textBody = log.TextBody;
            htmlBody = log.HtmlBody;
        }

        var attachments = log.Attachments
            .OrderBy(a => a.SortOrder)
            .Select(a => new EmailDispatchAttachment(
                a.FileName,
                a.ContentType,
                a.SizeBytes,
                a.Sha256Checksum,
                StorageKey: a.StorageKey))
            .ToList();

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["X-FleetSync-EmailLogId"] = log.Id.ToString("D"),
            ["X-FleetSync-SourceModule"] = log.SourceModule,
        };

        var dispatchMessage = new EmailDispatchMessage(
            log.Id,
            log.FromAddress,
            log.FromName,
            log.ReplyToAddress,
            log.ToAddresses,
            log.CcAddresses,
            log.BccAddresses,
            log.Subject,
            textBody,
            htmlBody,
            headers,
            attachments);

        try
        {
            var result = await transport.SendAsync(dispatchMessage, cancellationToken);
            var sentAt = clock.GetUtcNow();

            var spooledKeys = log.Attachments
                .Where(a => !string.IsNullOrWhiteSpace(a.StorageKey))
                .Select(a => a.StorageKey!)
                .ToList();

            log.MarkSent(result.ProviderMessageId, sentAt);
            foreach (var attachment in log.Attachments)
            {
                attachment.ClearStorageKey();
            }

            await TrySaveOutcomeAsync(db, cancellationToken);
            dispatchSignal.RemoveRedactedPayload(log.Id);
            await DeleteSpooledFilesAsync(attachmentStorage, spooledKeys);

            LogDispatched(log.Id, log.AttemptCount, result.ProviderMessageId ?? string.Empty);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (EmailDeliveryException deliveryEx)
        {
            var failureTime = clock.GetUtcNow();
            var nextRetryAt = failureTime + ComputeRetryDelay(log.AttemptCount, _options.Retry.BaseDelaySeconds);

            log.RecordFailure(
                deliveryEx.ErrorCode,
                deliveryEx.SanitizedMessage,
                deliveryEx.IsTransient,
                nextRetryAt,
                failureTime);

            await TrySaveOutcomeAsync(db, cancellationToken);
            if (log.Status == EmailDeliveryStatus.Failed)
            {
                dispatchSignal.RemoveRedactedPayload(log.Id);
            }

            LogDispatchFailed(log.Id, log.Status, log.AttemptCount, log.MaxAttempts, deliveryEx.ErrorCode);
        }
        catch (Exception ex)
        {
            var failureTime = clock.GetUtcNow();
            var nextRetryAt = failureTime + ComputeRetryDelay(log.AttemptCount, _options.Retry.BaseDelaySeconds);
            var sanitized = $"Unexpected delivery error ({ex.GetType().Name}).";

            log.RecordFailure(
                "email.unexpected_error",
                sanitized,
                isTransient: true,
                nextRetryAt,
                failureTime);

            await TrySaveOutcomeAsync(db, cancellationToken);
            if (log.Status == EmailDeliveryStatus.Failed)
            {
                dispatchSignal.RemoveRedactedPayload(log.Id);
            }

            LogDispatchFailed(log.Id, log.Status, log.AttemptCount, log.MaxAttempts, "email.unexpected_error");
        }

        return true;
    }

    private static bool IsEligibleToClaim(EmailLog log, DateTimeOffset now) =>
        log.Status == EmailDeliveryStatus.Queued
        || (log.Status == EmailDeliveryStatus.Retrying && (log.NextRetryAt is null || log.NextRetryAt <= now));

    private static async Task TrySaveOutcomeAsync(EmailDbContext db, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Row changed concurrently; avoid masking the transport result.
        }
    }

    private async Task DeleteSpooledFilesAsync(IAttachmentStorage attachmentStorage, IReadOnlyList<string> spooledKeys)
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

    [LoggerMessage(Level = LogLevel.Information, Message = "Email dispatch worker is disabled (Email:WorkerEnabled = false).")]
    private partial void LogWorkerDisabled();

    [LoggerMessage(Level = LogLevel.Warning, Message = "Email dispatch cycle failed; retrying on next poll.")]
    private partial void LogCycleFailed(Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Recovered {Count} stale sending email log(s).")]
    private partial void LogRecoveredStale(int count);

    [LoggerMessage(Level = LogLevel.Information, Message = "Delivered email {EmailLogId} on attempt {AttemptCount} (MessageId={MessageId}).")]
    private partial void LogDispatched(Guid emailLogId, int attemptCount, string messageId);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Email {EmailLogId} delivery transitioned to {Status} (Attempt {AttemptCount}/{MaxAttempts}, ErrorCode={ErrorCode}).")]
    private partial void LogDispatchFailed(Guid emailLogId, EmailDeliveryStatus status, int attemptCount, int maxAttempts, string errorCode);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to delete spool file {StorageKey} after delivery.")]
    private partial void LogSpoolCleanupFailed(Exception exception, string storageKey);
}
