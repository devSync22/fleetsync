using System.Text.Json;
using FleetSync.Modules.Email.Application.Common;
using FleetSync.Modules.Email.Contracts;
using FleetSync.Modules.Email.Domain;
using FleetSync.Modules.Email.Infrastructure.Delivery;
using FleetSync.Modules.Email.Infrastructure.Persistence;
using FleetSync.Modules.Email.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace FleetSync.Modules.Email.Application.Logs;

/// <summary>
/// Fleet Administrator queries and lifecycle actions (list, detail with redaction, manual retry, cancel)
/// over <c>email."EmailLogs"</c> (docs/design/email-module-plan.md §8).
/// </summary>
internal sealed partial class EmailLogService(
    EmailDbContext db,
    IAttachmentStorage attachmentStorage,
    EmailDispatchSignal dispatchSignal,
    IOptions<EmailOptions> options,
    TimeProvider clock,
    ILogger<EmailLogService> logger)
{
    private readonly EmailOptions _options = options.Value;

    public async Task<EmailLogPage> ListAsync(EmailLogListQuery query, CancellationToken cancellationToken = default)
    {
        var baseQuery = ApplyNonStatusFilters(db.EmailLogs.AsNoTracking(), query);

        var groupedCounts = await baseQuery
            .GroupBy(e => e.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToListAsync(cancellationToken);

        var statusCounts = Enum.GetValues<EmailDeliveryStatus>()
            .ToDictionary(s => JsonNamingPolicy.KebabCaseLower.ConvertName(s.ToString()), _ => 0);

        foreach (var group in groupedCounts)
        {
            var key = JsonNamingPolicy.KebabCaseLower.ConvertName(group.Status.ToString());
            statusCounts[key] = group.Count;
        }

        var filtered = query.StatusFilter is { } status
            ? baseQuery.Where(e => e.Status == status)
            : baseQuery;

        var totalCount = query.StatusFilter is { } selected
            ? statusCounts[JsonNamingPolicy.KebabCaseLower.ConvertName(selected.ToString())]
            : statusCounts.Values.Sum();

        var page = query.PageOrDefault;
        var pageSize = query.PageSizeOrDefault;

        var rows = await filtered
            .OrderByDescending(e => e.CreatedAt)
            .ThenByDescending(e => e.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(e => new
            {
                e.Id,
                e.SourceModule,
                e.CorrelationType,
                e.CorrelationId,
                e.Subject,
                e.ToAddresses,
                e.CcAddresses,
                e.BccAddresses,
                AttachmentCount = e.Attachments.Count,
                e.Status,
                e.AttemptCount,
                e.MaxAttempts,
                e.NextRetryAt,
                e.SentAt,
                e.LastErrorCode,
                e.CreatedAt,
            })
            .ToListAsync(cancellationToken);

        var items = rows
            .Select(r => new EmailLogSummaryResponse(
                r.Id,
                r.SourceModule,
                r.CorrelationType,
                r.CorrelationId,
                r.Subject,
                r.ToAddresses,
                r.CcAddresses.Count,
                r.BccAddresses.Count,
                r.AttachmentCount,
                r.Status,
                r.AttemptCount,
                r.MaxAttempts,
                r.NextRetryAt,
                r.SentAt,
                r.LastErrorCode,
                r.CreatedAt))
            .ToList();

        return new EmailLogPage(items, page, pageSize, totalCount, statusCounts);
    }

    public async Task<Result<EmailLogDetailResponse>> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var log = await db.EmailLogs.AsNoTracking()
            .Include(e => e.Attachments.OrderBy(a => a.SortOrder))
            .SingleOrDefaultAsync(e => e.Id == id, cancellationToken);

        return log is null ? EmailErrors.NotFound : MapDetail(log);
    }

    public async Task<Result<EmailLogDetailResponse>> RetryAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var log = await db.EmailLogs
            .Include(e => e.Attachments.OrderBy(a => a.SortOrder))
            .SingleOrDefaultAsync(e => e.Id == id, cancellationToken);

        if (log is null)
        {
            return EmailErrors.NotFound;
        }

        if (!log.CanRetry)
        {
            return EmailErrors.CannotRetry;
        }

        log.QueueManualRetry(clock.GetUtcNow());

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return EmailErrors.CannotRetry;
        }

        if (_options.WorkerEnabled)
        {
            dispatchSignal.Notify();
        }

        LogManualRetry(log.Id);
        return MapDetail(log);
    }

    public async Task<Result> CancelAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var log = await db.EmailLogs
            .Include(e => e.Attachments)
            .SingleOrDefaultAsync(e => e.Id == id, cancellationToken);

        if (log is null)
        {
            return EmailErrors.NotFound;
        }

        if (!log.CanCancel)
        {
            return EmailErrors.CannotCancel;
        }

        var spooledKeys = log.Attachments
            .Where(a => !string.IsNullOrWhiteSpace(a.StorageKey))
            .Select(a => a.StorageKey!)
            .ToList();

        log.Cancel(clock.GetUtcNow());
        foreach (var attachment in log.Attachments)
        {
            attachment.ClearStorageKey();
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return EmailErrors.CannotCancel;
        }

        dispatchSignal.RemoveRedactedPayload(log.Id);
        await CleanupSpooledFilesAsync(spooledKeys);

        LogCancelled(log.Id);
        return Result.Success();
    }

    private IQueryable<EmailLog> ApplyNonStatusFilters(IQueryable<EmailLog> source, EmailLogListQuery query)
    {
        if (!string.IsNullOrWhiteSpace(query.SourceModule))
        {
            var module = query.SourceModule.Trim();
            source = source.Where(e => EF.Functions.ILike(e.SourceModule, module));
        }

        if (!string.IsNullOrWhiteSpace(query.CorrelationType))
        {
            var correlationType = query.CorrelationType.Trim();
            source = source.Where(e => e.CorrelationType != null && EF.Functions.ILike(e.CorrelationType, correlationType));
        }

        if (!string.IsNullOrWhiteSpace(query.CorrelationId))
        {
            var correlationId = query.CorrelationId.Trim();
            source = source.Where(e => e.CorrelationId == correlationId);
        }

        if (query.From.HasValue)
        {
            var from = query.From.Value.ToUniversalTime();
            source = source.Where(e => e.CreatedAt >= from);
        }

        if (query.To.HasValue)
        {
            var to = query.To.Value.ToUniversalTime();
            source = source.Where(e => e.CreatedAt <= to);
        }

        if (!string.IsNullOrWhiteSpace(query.Recipient))
        {
            var pattern = $"%{EscapeLike(query.Recipient.Trim())}%";
            var matchingIds = db.Database.SqlQuery<Guid>(
                $"""
                 SELECT "Id" AS "Value"
                 FROM email."EmailLogs"
                 WHERE "ToAddresses"::text ILIKE {pattern} ESCAPE '\'
                    OR "CcAddresses"::text ILIKE {pattern} ESCAPE '\'
                 """);

            source = source.Where(e => matchingIds.Contains(e.Id));
        }

        return source;
    }

    private static EmailLogDetailResponse MapDetail(EmailLog log) => new(
        log.Id,
        log.FromAddress,
        log.FromName,
        log.ReplyToAddress,
        log.ToAddresses,
        log.CcAddresses,
        log.BccAddresses,
        log.Subject,
        log.IsBodyRedacted ? null : log.TextBody,
        log.IsBodyRedacted ? null : log.HtmlBody,
        log.TemplateKey,
        log.IsBodyRedacted,
        log.SourceModule,
        log.CorrelationType,
        log.CorrelationId,
        log.RequestedByUserId,
        log.Status,
        log.AttemptCount,
        log.MaxAttempts,
        log.NextRetryAt,
        log.LastAttemptAt,
        log.SentAt,
        log.ProviderMessageId,
        log.LastErrorCode,
        log.LastErrorMessage,
        log.Attachments
            .OrderBy(a => a.SortOrder)
            .Select(a => new EmailAttachmentResponse(
                a.Id,
                a.FileName,
                a.ContentType,
                a.SizeBytes,
                a.Sha256Checksum,
                a.DocumentId))
            .ToList(),
        log.CreatedAt,
        log.UpdatedAt);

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

    private static string EscapeLike(string text) =>
        text.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    [LoggerMessage(Level = LogLevel.Information, Message = "Admin queued manual retry for email {EmailLogId}.")]
    private partial void LogManualRetry(Guid emailLogId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Admin cancelled email {EmailLogId}.")]
    private partial void LogCancelled(Guid emailLogId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to delete spool file {StorageKey} during email cancellation.")]
    private partial void LogSpoolCleanupFailed(Exception exception, string storageKey);
}
