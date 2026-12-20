using FleetSync.Modules.Email.Contracts;
using FleetSync.Modules.Email.Infrastructure.Storage;
using Microsoft.Extensions.Options;
using MimeKit;
using MimeKit.Utils;

namespace FleetSync.Modules.Email.Infrastructure.Delivery;

/// <summary>
/// Shared <see cref="MimeMessage"/> builder used by both <see cref="PickupEmailTransport"/> and
/// <see cref="MailKitSmtpTransport"/> so Pickup <c>.eml</c> files and SMTP deliveries produce identical MIME output.
/// </summary>
internal sealed class MimeMessageFactory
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

    public static readonly FormatOptions WireFormatOptions = CreateWireFormatOptions();

    private readonly EmailOptions _options;
    private readonly IAttachmentStorage _attachmentStorage;
    private readonly TimeProvider _clock;

    public MimeMessageFactory(
        IOptions<EmailOptions> options,
        IAttachmentStorage attachmentStorage,
        TimeProvider clock)
    {
        _options = options.Value;
        _attachmentStorage = attachmentStorage;
        _clock = clock;
    }

    public async Task<MimeMessage> CreateAsync(EmailDispatchMessage message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (message.To.Count == 0)
        {
            throw EmailDeliveryException.Permanent("email.invalid_message", "At least one To recipient is required.");
        }

        var mime = new MimeMessage
        {
            Date = _clock.GetUtcNow(),
            Subject = message.Subject ?? string.Empty,
            MessageId = MimeUtils.GenerateMessageId(),
        };

        var fromAddress = string.IsNullOrWhiteSpace(message.FromAddress) ? _options.FromAddress : message.FromAddress.Trim();
        var fromName = string.IsNullOrWhiteSpace(message.FromName) ? _options.FromName : message.FromName.Trim();
        mime.From.Add(ParseMailbox(fromAddress, fromName, "From"));

        var replyTo = string.IsNullOrWhiteSpace(message.ReplyToAddress) ? _options.ReplyToAddress : message.ReplyToAddress;
        if (!string.IsNullOrWhiteSpace(replyTo))
        {
            mime.ReplyTo.Add(ParseMailbox(replyTo.Trim(), displayName: null, "Reply-To"));
        }

        AddRecipients(mime.To, message.To, "To");
        AddRecipients(mime.Cc, message.Cc, "Cc");
        AddRecipients(mime.Bcc, message.Bcc, "Bcc");

        if (message.Headers is not null)
        {
            foreach (var (headerName, headerValue) in message.Headers)
            {
                if (string.IsNullOrWhiteSpace(headerName))
                {
                    continue;
                }

                var trimmedName = headerName.Trim();
                if (ReservedHeaders.Contains(trimmedName))
                {
                    continue;
                }

                if (headerValue is null || ContainsControlLineBreaks(trimmedName) || ContainsControlLineBreaks(headerValue))
                {
                    throw EmailDeliveryException.Permanent("email.invalid_header", $"Email header '{trimmedName}' contains invalid characters.");
                }

                mime.Headers.Replace(trimmedName, headerValue);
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
                await AddAttachmentAsync(bodyBuilder, attachment, cancellationToken);
            }
        }

        mime.Body = bodyBuilder.ToMessageBody();
        return mime;
    }

    private async Task AddAttachmentAsync(
        BodyBuilder bodyBuilder,
        EmailDispatchAttachment attachment,
        CancellationToken cancellationToken)
    {
        var contentType = ContentType.TryParse(attachment.ContentType, out var parsed)
            ? parsed
            : new ContentType("application", "octet-stream");

        if (!attachment.Content.IsEmpty)
        {
            bodyBuilder.Attachments.Add(attachment.FileName, attachment.Content.ToArray(), contentType);
            return;
        }

        if (!string.IsNullOrWhiteSpace(attachment.StorageKey))
        {
            await using var stream = await _attachmentStorage.OpenReadAsync(attachment.StorageKey, cancellationToken);
            if (stream is null)
            {
                throw EmailDeliveryException.Permanent(
                    "email.attachment_missing",
                    $"Spooled attachment '{attachment.FileName}' was not found in spool storage.");
            }

            await bodyBuilder.Attachments.AddAsync(attachment.FileName, stream, contentType, cancellationToken);
            return;
        }

        throw EmailDeliveryException.Permanent(
            "email.invalid_attachment",
            $"Attachment '{attachment.FileName}' has neither inline content nor a storage key.");
    }

    private static void AddRecipients(InternetAddressList target, IReadOnlyList<EmailRecipient>? recipients, string fieldName)
    {
        if (recipients is null)
        {
            return;
        }

        foreach (var recipient in recipients)
        {
            var displayName = string.IsNullOrWhiteSpace(recipient.DisplayName) ? null : recipient.DisplayName.Trim();
            target.Add(ParseMailbox(recipient.Email, displayName, fieldName));
        }
    }

    private static MailboxAddress ParseMailbox(string? address, string? displayName, string fieldName)
    {
        if (string.IsNullOrWhiteSpace(address) || !MailboxAddress.TryParse(address.Trim(), out var parsed))
        {
            throw EmailDeliveryException.Permanent("email.invalid_address", $"Invalid {fieldName} email address.");
        }

        return new MailboxAddress(displayName ?? parsed.Name ?? string.Empty, parsed.Address);
    }

    private static bool ContainsControlLineBreaks(string value) =>
        value.Contains('\r', StringComparison.Ordinal) || value.Contains('\n', StringComparison.Ordinal);

    private static FormatOptions CreateWireFormatOptions()
    {
        var options = FormatOptions.Default.Clone();
        // Never expose Bcc recipients in written .eml headers or MIME output (FR-EMAIL-001).
        options.HiddenHeaders.Add(HeaderId.Bcc);
        return options;
    }
}
