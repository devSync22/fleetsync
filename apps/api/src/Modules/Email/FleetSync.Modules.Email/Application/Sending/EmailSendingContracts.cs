using FleetSync.Modules.Email.Contracts;
using FluentValidation;
using Microsoft.Extensions.Options;
using MimeKit;

namespace FleetSync.Modules.Email.Application.Sending;

internal sealed record SendEmailAttachmentHttpRequest(string FileName, string ContentType, string ContentBase64);

internal sealed record SendEmailHttpRequest(
    IReadOnlyList<EmailRecipient>? To,
    string? Subject = null,
    string? TextBody = null,
    string? HtmlBody = null,
    IReadOnlyList<EmailRecipient>? Cc = null,
    IReadOnlyList<EmailRecipient>? Bcc = null,
    IReadOnlyList<SendEmailAttachmentHttpRequest>? Attachments = null,
    string? TemplateKey = null,
    IReadOnlyDictionary<string, string>? TemplateVariables = null,
    string? ReplyTo = null,
    string? SourceModule = null,
    string? CorrelationType = null,
    string? CorrelationId = null,
    string? IdempotencyKey = null,
    bool RedactBodyInLog = false);

internal sealed record SendTestEmailRequest(string? To, string? Subject = null, string? Body = null);

internal static class EmailAttachmentRules
{
    public static readonly HashSet<string> BlockedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".dll", ".bat", ".cmd", ".com", ".msi", ".msp", ".scr",
        ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh", ".ps1", ".psm1", ".psd1",
        ".sh", ".bash", ".csh", ".pif", ".hta", ".cpl", ".reg", ".jar", ".apk", ".deb", ".rpm", ".app",
    };

    public static readonly HashSet<string> BlockedMimeTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "application/x-msdownload",
        "application/x-msdos-program",
        "application/x-executable",
        "application/x-dosexec",
        "application/x-sh",
        "application/x-bat",
        "application/x-csh",
        "application/javascript",
        "application/x-javascript",
        "text/javascript",
        "application/vnd.microsoft.portable-executable",
        "application/java-archive",
    };

    public static string SanitizeFileName(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return string.Empty;
        }

        var leaf = Path.GetFileName(fileName.Replace('\\', '/'));
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(leaf.Where(c => !invalid.Contains(c) && !char.IsControl(c)).ToArray()).Trim();
        return cleaned.Length > 255 ? cleaned[^255..] : cleaned;
    }

    public static bool IsValidMimeType(string? contentType) =>
        !string.IsNullOrWhiteSpace(contentType)
        && contentType.Trim().Length <= 120
        && contentType.Contains('/', StringComparison.Ordinal)
        && ContentType.TryParse(contentType.Trim(), out _);

    public static bool IsBlockedAttachment(string fileName, string? contentType)
    {
        var ext = Path.GetExtension(fileName);
        if (!string.IsNullOrEmpty(ext) && BlockedExtensions.Contains(ext))
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(contentType))
        {
            var mediaType = contentType.Split(';', 2)[0].Trim();
            if (BlockedMimeTypes.Contains(mediaType))
            {
                return true;
            }
        }

        return false;
    }
}

internal static class EmailValidationHelpers
{
    public static bool IsValidEmailAddress(string? email) =>
        !string.IsNullOrWhiteSpace(email)
        && email.Trim().Length <= 320
        && MailboxAddress.TryParse(email.Trim(), out var parsed)
        && !string.IsNullOrWhiteSpace(parsed.Address)
        && parsed.Address.Contains('@', StringComparison.Ordinal);

    public static IReadOnlyList<EmailRecipient> DeduplicateRecipients(IReadOnlyList<EmailRecipient>? recipients)
    {
        if (recipients is null || recipients.Count == 0)
        {
            return [];
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<EmailRecipient>(recipients.Count);

        foreach (var recipient in recipients)
        {
            if (recipient is null || string.IsNullOrWhiteSpace(recipient.Email))
            {
                continue;
            }

            var normalized = recipient.Email.Trim().ToLowerInvariant();
            if (seen.Add(normalized))
            {
                var displayName = string.IsNullOrWhiteSpace(recipient.DisplayName) ? null : recipient.DisplayName.Trim();
                result.Add(new EmailRecipient(normalized, displayName));
            }
        }

        return result;
    }

    public static int CountUniqueRecipients(EmailMessageRequest request)
    {
        var to = DeduplicateRecipients(request.To);
        var cc = DeduplicateRecipients(request.Cc);
        var bcc = DeduplicateRecipients(request.Bcc);
        return to.Count + cc.Count + bcc.Count;
    }
}

internal sealed class EmailMessageRequestValidator : AbstractValidator<EmailMessageRequest>
{
    public EmailMessageRequestValidator(IOptions<EmailOptions> options, IEmailTemplateRenderer templates)
    {
        var limits = options.Value.Limits;

        RuleFor(r => r.To)
            .NotNull()
            .Must(to => to is { Count: > 0 })
            .WithMessage("At least one To recipient is required.");

        RuleForEach(r => r.To).ChildRules(recipient =>
        {
            recipient.RuleFor(x => x.Email)
                .Must(EmailValidationHelpers.IsValidEmailAddress)
                .WithMessage("Recipient email address is invalid.");
            recipient.RuleFor(x => x.DisplayName)
                .MaximumLength(150);
        });

        RuleForEach(r => r.Cc).ChildRules(recipient =>
        {
            recipient.RuleFor(x => x.Email)
                .Must(EmailValidationHelpers.IsValidEmailAddress)
                .WithMessage("Cc email address is invalid.");
            recipient.RuleFor(x => x.DisplayName)
                .MaximumLength(150);
        });

        RuleForEach(r => r.Bcc).ChildRules(recipient =>
        {
            recipient.RuleFor(x => x.Email)
                .Must(EmailValidationHelpers.IsValidEmailAddress)
                .WithMessage("Bcc email address is invalid.");
            recipient.RuleFor(x => x.DisplayName)
                .MaximumLength(150);
        });

        RuleFor(r => r)
            .Must(r => EmailValidationHelpers.CountUniqueRecipients(r) <= limits.MaxRecipientsPerMessage)
            .WithName("To")
            .WithMessage($"Combined recipients cannot exceed {limits.MaxRecipientsPerMessage}.");

        RuleFor(r => r.ReplyTo)
            .Must(EmailValidationHelpers.IsValidEmailAddress)
            .When(r => !string.IsNullOrWhiteSpace(r.ReplyTo))
            .WithMessage("ReplyTo must be a valid email address.");

        RuleFor(r => r.SourceModule)
            .NotEmpty()
            .MaximumLength(50);

        RuleFor(r => r.CorrelationType).MaximumLength(50);
        RuleFor(r => r.CorrelationId).MaximumLength(100);
        RuleFor(r => r.IdempotencyKey).MaximumLength(120);

        RuleFor(r => r.TemplateKey)
            .MaximumLength(100)
            .Must(key => templates.IsRegistered(key!))
            .When(r => !string.IsNullOrWhiteSpace(r.TemplateKey))
            .WithMessage("Unknown email template key.");

        RuleFor(r => r.Subject)
            .MaximumLength(300);

        RuleFor(r => r.Subject)
            .NotEmpty()
            .When(r => string.IsNullOrWhiteSpace(r.TemplateKey))
            .WithMessage("Subject is required when TemplateKey is not provided.");

        RuleFor(r => r)
            .Must(r => !string.IsNullOrWhiteSpace(r.TextBody) || !string.IsNullOrWhiteSpace(r.HtmlBody))
            .When(r => string.IsNullOrWhiteSpace(r.TemplateKey))
            .WithName("TextBody")
            .WithMessage("Provide TextBody, HtmlBody, or a registered TemplateKey.");

        RuleFor(r => r.Attachments)
            .Must(attachments => attachments is null || attachments.Count <= limits.MaxAttachmentsPerMessage)
            .WithMessage($"At most {limits.MaxAttachmentsPerMessage} attachments are allowed per email.");

        RuleFor(r => r.Attachments)
            .Must(attachments => attachments is null || attachments.Sum(a => (long)a.Content.Length) <= limits.MaxTotalAttachmentSizeBytes)
            .WithMessage($"Total attachment size cannot exceed {limits.MaxTotalAttachmentSizeBytes} bytes.");

        RuleForEach(r => r.Attachments).ChildRules(attachment =>
        {
            attachment.RuleFor(a => a.FileName)
                .Must(name => !string.IsNullOrWhiteSpace(EmailAttachmentRules.SanitizeFileName(name)))
                .WithMessage("Attachment file name is required.");

            attachment.RuleFor(a => a.ContentType)
                .Must(EmailAttachmentRules.IsValidMimeType)
                .WithMessage("Attachment content type must be a valid MIME media type.");

            attachment.RuleFor(a => a)
                .Must(a => !EmailAttachmentRules.IsBlockedAttachment(
                    EmailAttachmentRules.SanitizeFileName(a.FileName),
                    a.ContentType))
                .WithName("FileName")
                .WithMessage("Executable or script attachments are not permitted.");

            attachment.RuleFor(a => a.Content)
                .Must(content => content.Length > 0 && content.Length <= limits.MaxAttachmentSizeBytes)
                .WithMessage($"Each attachment must be between 1 and {limits.MaxAttachmentSizeBytes} bytes.");
        });
    }
}

internal sealed class SendTestEmailRequestValidator : AbstractValidator<SendTestEmailRequest>
{
    public SendTestEmailRequestValidator()
    {
        RuleFor(r => r.To)
            .NotEmpty()
            .Must(EmailValidationHelpers.IsValidEmailAddress)
            .WithMessage("Enter a valid recipient email address.");

        RuleFor(r => r.Subject).MaximumLength(300);
        RuleFor(r => r.Body).MaximumLength(10_000);
    }
}
