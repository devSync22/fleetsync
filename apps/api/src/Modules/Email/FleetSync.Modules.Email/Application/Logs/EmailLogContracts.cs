using System.Text.Json;
using FleetSync.Modules.Email.Contracts;
using FluentValidation;

namespace FleetSync.Modules.Email.Application.Logs;

internal sealed record EmailLogListQuery(
    string? Status = null,
    string? SourceModule = null,
    string? Recipient = null,
    string? CorrelationType = null,
    string? CorrelationId = null,
    DateTimeOffset? From = null,
    DateTimeOffset? To = null,
    int? Page = null,
    int? PageSize = null)
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    public static readonly IReadOnlyDictionary<string, EmailDeliveryStatus> StatusFilters =
        Enum.GetValues<EmailDeliveryStatus>()
            .ToDictionary(s => JsonNamingPolicy.KebabCaseLower.ConvertName(s.ToString()), StringComparer.OrdinalIgnoreCase);

    public EmailDeliveryStatus? StatusFilter =>
        !string.IsNullOrWhiteSpace(Status) && StatusFilters.TryGetValue(Status.Trim(), out var parsed) ? parsed : null;

    public int PageOrDefault => Page ?? 1;

    public int PageSizeOrDefault => PageSize ?? DefaultPageSize;
}

internal sealed class EmailLogListQueryValidator : AbstractValidator<EmailLogListQuery>
{
    public EmailLogListQueryValidator()
    {
        RuleFor(q => q.Status)
            .Must(s => EmailLogListQuery.StatusFilters.ContainsKey(s!.Trim()))
            .When(q => !string.IsNullOrWhiteSpace(q.Status))
            .WithMessage($"Use one of: {string.Join(", ", EmailLogListQuery.StatusFilters.Keys)}.");

        RuleFor(q => q.SourceModule).MaximumLength(50);
        RuleFor(q => q.Recipient).MaximumLength(320);
        RuleFor(q => q.CorrelationType).MaximumLength(50);
        RuleFor(q => q.CorrelationId).MaximumLength(100);

        RuleFor(q => q.To)
            .GreaterThanOrEqualTo(q => q.From!.Value)
            .When(q => q.From.HasValue && q.To.HasValue)
            .WithMessage("'to' must be greater than or equal to 'from'.");

        RuleFor(q => q.Page).GreaterThanOrEqualTo(1);
        RuleFor(q => q.PageSize).InclusiveBetween(1, EmailLogListQuery.MaxPageSize);
    }
}

internal sealed record EmailLogSummaryResponse(
    Guid Id,
    string SourceModule,
    string? CorrelationType,
    string? CorrelationId,
    string Subject,
    IReadOnlyList<EmailRecipient> To,
    int CcCount,
    int BccCount,
    int AttachmentCount,
    EmailDeliveryStatus Status,
    int AttemptCount,
    int MaxAttempts,
    DateTimeOffset? NextRetryAt,
    DateTimeOffset? SentAt,
    string? LastErrorCode,
    DateTimeOffset CreatedAt);

internal sealed record EmailLogPage(
    IReadOnlyList<EmailLogSummaryResponse> Items,
    int Page,
    int PageSize,
    int TotalCount,
    IReadOnlyDictionary<string, int> StatusCounts);

internal sealed record EmailAttachmentResponse(
    Guid Id,
    string FileName,
    string ContentType,
    long SizeBytes,
    string Sha256Checksum,
    Guid? DocumentId);

internal sealed record EmailLogDetailResponse(
    Guid Id,
    string FromAddress,
    string? FromName,
    string? ReplyToAddress,
    IReadOnlyList<EmailRecipient> To,
    IReadOnlyList<EmailRecipient> Cc,
    IReadOnlyList<EmailRecipient> Bcc,
    string Subject,
    string? TextBody,
    string? HtmlBody,
    string? TemplateKey,
    bool IsBodyRedacted,
    string SourceModule,
    string? CorrelationType,
    string? CorrelationId,
    Guid? RequestedByUserId,
    EmailDeliveryStatus Status,
    int AttemptCount,
    int MaxAttempts,
    DateTimeOffset? NextRetryAt,
    DateTimeOffset? LastAttemptAt,
    DateTimeOffset? SentAt,
    string? ProviderMessageId,
    string? LastErrorCode,
    string? LastErrorMessage,
    IReadOnlyList<EmailAttachmentResponse> Attachments,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);
