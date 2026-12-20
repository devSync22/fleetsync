using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace FleetSync.Modules.Email.Infrastructure.Delivery;

/// <summary>
/// Development and test email transport: writes each rendered message as a standard RFC 5322 <c>.eml</c> file
/// into <see cref="EmailOptions.PickupDirectory"/> using <see cref="MimeMessageFactory"/> instead of connecting to SMTP.
/// Never logs message bodies, tokens, Bcc recipients, or credentials (NFR-EMAIL-001, NFR-EMAIL-002).
/// </summary>
internal sealed partial class PickupEmailTransport : IEmailTransport
{
    private readonly MimeMessageFactory _messageFactory;
    private readonly string _pickupDirectory;
    private readonly TimeProvider _clock;
    private readonly ILogger<PickupEmailTransport> _logger;

    public PickupEmailTransport(
        MimeMessageFactory messageFactory,
        IOptions<EmailOptions> options,
        IHostEnvironment environment,
        TimeProvider clock,
        ILogger<PickupEmailTransport> logger)
    {
        _messageFactory = messageFactory;
        _pickupDirectory = Path.GetFullPath(Path.Combine(environment.ContentRootPath, options.Value.PickupDirectory));
        _clock = clock;
        _logger = logger;
    }

    public async Task<EmailTransportResult> SendAsync(EmailDispatchMessage message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        var mime = await _messageFactory.CreateAsync(message, cancellationToken);
        var now = _clock.GetUtcNow();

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
            await mime.WriteToAsync(MimeMessageFactory.WireFormatOptions, stream, cancellationToken);
            await stream.FlushAsync(cancellationToken);
        }

        LogSaved(message.EmailLogId, message.To.Count, message.Subject, fileName);
        return new EmailTransportResult(mime.MessageId);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Email {EmailLogId} to {RecipientCount} recipient(s) | {Subject} | saved as {FileName}")]
    private partial void LogSaved(Guid emailLogId, int recipientCount, string subject, string fileName);
}
