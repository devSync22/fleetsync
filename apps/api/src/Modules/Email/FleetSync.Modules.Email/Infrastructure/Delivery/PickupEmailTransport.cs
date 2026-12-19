using FleetSync.Modules.Email.Contracts;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit;
using MimeKit.Utils;

namespace FleetSync.Modules.Email.Infrastructure.Delivery;

/// <summary>
/// Development and test email transport: writes each rendered message as a standard RFC 5322 <c>.eml</c> file
/// into <see cref="EmailOptions.PickupDirectory"/> using <see cref="MimeMessage"/> instead of connecting to SMTP.
/// Never logs message bodies, tokens, Bcc recipients, or credentials (NFR-EMAIL-001, NFR-EMAIL-002).
/// </summary>
internal sealed partial class PickupEmailTransport : IEmailTransport
{
    private static readonly HashSet<string> ReservedHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "From",
        "Sender",
        "Reply-To",
        "To",
        "Cc",
        "Bcc",
        "Subject",
        "Date",
        "Message-Id",
        "MIME-Version",
        "Content-Type",
        "Content-Transfer-Encoding",
    };

    private static readonly FormatOptions EmlFormatOptions = CreateFormatOptions();

    private readonly EmailOptions _options;
    private readonly string _pickupDirectory;
    private readonly string _spoolDirectory;
    private readonly TimeProvider _clock;
    private readonly ILogger<PickupEmailTransport> _logger;

    public PickupEmailTransport(
        IOptions<EmailOptions> options,
        IHostEnvironment environment,
        TimeProvider clock,
        ILogger<PickupEmailTransport> logger)
    {
        _options = options.Value;
        _pickupDirectory = Path.GetFullPath(Path.Combine(environment.ContentRootPath, _options.PickupDirectory));
        _spoolDirectory = Path.GetFullPath(Path.Combine(environment.ContentRootPath, _options.AttachmentSpoolPath));
        _clock = clock;
        _logger = logger;
    }

    public async Task<EmailTransportResult> SendAsync(EmailDispatchMessage message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (message.To.Count == 0)
        {
            throw new ArgumentException("At least one To recipient is required.", nameof(message));
        }

        var now = _clock.GetUtcNow();
        var mime = await BuildMimeMessageAsync(message, now, cancellationToken);

        Directory.CreateDirectory(_pickupDirectory);

        // Sortable UTC timestamp + random suffix keeps concurrent/retried writes distinct and avoids exposing recipient addresses.
        var fileName = $"{now:yyyyMMdd-HHmmss-fff}-{Guid.NewGuid():N}.eml";
        var filePath = Path.Combine(_pickupDirectory, fileName);

        await using (var stream = new FileStream(
            filePath,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None,
            bufferSize: 4096,
            useAsync: true))
        {
            await mime.WriteToAsync(EmlFormatOptions, stream, cancellationToken);
            await stream.FlushAsync(cancellationToken);
        }

        LogSaved(message.EmailLogId, message.To.Count, message.Subject, fileName);
        return new EmailTransportResult(mime.MessageId);
    }

    private async Task<MimeMessage> BuildMimeMessageAsync(
        EmailDispatchMessage message,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var fromAddress = string.IsNullOrWhiteSpace(message.FromAddress) ? _options.FromAddress : message.FromAddress.Trim();
        var fromName = string.IsNullOrWhiteSpace(message.FromName) ? _options.FromName : message.FromName.Trim();

        var mime = new MimeMessage
        {
            Date = now,
            Subject = message.Subject,
            MessageId = MimeUtils.GenerateMessageId(),
        };

        mime.From.Add(new MailboxAddress(fromName, fromAddress));

        var replyTo = string.IsNullOrWhiteSpace(message.ReplyToAddress) ? _options.ReplyToAddress : message.ReplyToAddress;
        if (!string.IsNullOrWhiteSpace(replyTo))
        {
            mime.ReplyTo.Add(MailboxAddress.Parse(replyTo.Trim()));
        }

        AddRecipients(mime.To, message.To);
        AddRecipients(mime.Cc, message.Cc);
        AddRecipients(mime.Bcc, message.Bcc);

        if (message.Headers is not null)
        {
            foreach (var (headerName, headerValue) in message.Headers)
            {
                if (string.IsNullOrWhiteSpace(headerName) || ReservedHeaders.Contains(headerName.Trim()))
                {
                    continue;
                }

                mime.Headers.Replace(headerName.Trim(), headerValue);
            }
        }

        var bodyBuilder = new BodyBuilder
        {
            TextBody = message.TextBody,
            HtmlBody = message.HtmlBody,
        };

        if (message.Attachments is { Count: > 0 })
        {
            foreach (var attachment in message.Attachments)
            {
                var content = await ReadAttachmentBytesAsync(attachment, cancellationToken);
                var contentType = ContentType.TryParse(attachment.ContentType, out var parsed)
                    ? parsed
                    : new ContentType("application", "octet-stream");

                bodyBuilder.Attachments.Add(attachment.FileName, content, contentType);
            }
        }

        mime.Body = bodyBuilder.ToMessageBody();
        return mime;
    }

    private async Task<byte[]> ReadAttachmentBytesAsync(
        EmailDispatchAttachment attachment,
        CancellationToken cancellationToken)
    {
        if (!attachment.Content.IsEmpty)
        {
            return attachment.Content.ToArray();
        }

        if (!string.IsNullOrWhiteSpace(attachment.StorageKey))
        {
            var fullPath = Path.GetFullPath(Path.Combine(_spoolDirectory, attachment.StorageKey));
            var spoolPrefix = _spoolDirectory.EndsWith(Path.DirectorySeparatorChar)
                ? _spoolDirectory
                : _spoolDirectory + Path.DirectorySeparatorChar;

            if (!fullPath.StartsWith(spoolPrefix, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"Attachment storage key '{attachment.StorageKey}' escapes the spool directory.");
            }

            return await File.ReadAllBytesAsync(fullPath, cancellationToken);
        }

        throw new InvalidOperationException($"Attachment '{attachment.FileName}' has neither inline content nor a storage key.");
    }

    private static void AddRecipients(InternetAddressList target, IReadOnlyList<EmailRecipient>? recipients)
    {
        if (recipients is null)
        {
            return;
        }

        foreach (var recipient in recipients)
        {
            target.Add(new MailboxAddress(recipient.DisplayName?.Trim() ?? string.Empty, recipient.Email.Trim()));
        }
    }

    private static FormatOptions CreateFormatOptions()
    {
        var options = FormatOptions.Default.Clone();
        // Never expose Bcc recipients in written .eml headers (FR-EMAIL-001).
        options.HiddenHeaders.Add(HeaderId.Bcc);
        return options;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Email {EmailLogId} to {RecipientCount} recipient(s) | {Subject} | saved as {FileName}")]
    private partial void LogSaved(Guid emailLogId, int recipientCount, string subject, string fileName);
}
