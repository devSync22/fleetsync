using System.Net.Sockets;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace FleetSync.Modules.Email.Infrastructure.Delivery;

/// <summary>
/// Production SMTP email transport backed by <see cref="SmtpClient"/>.
/// Creates and disposes one <see cref="SmtpClient"/> per send so connections never leak across concurrent dispatches,
/// and classifies failures into sanitized transient vs. permanent <see cref="EmailDeliveryException"/> instances.
/// </summary>
internal sealed partial class MailKitSmtpTransport : IEmailTransport
{
    private readonly MimeMessageFactory _messageFactory;
    private readonly EmailOptions _options;
    private readonly ILogger<MailKitSmtpTransport> _logger;

    public MailKitSmtpTransport(
        MimeMessageFactory messageFactory,
        IOptions<EmailOptions> options,
        ILogger<MailKitSmtpTransport> logger)
    {
        _messageFactory = messageFactory;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<EmailTransportResult> SendAsync(EmailDispatchMessage message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        var smtp = _options.Smtp ?? throw EmailDeliveryException.Permanent(
            "smtp.invalid_configuration",
            "SMTP configuration section is missing.");

        if (string.IsNullOrWhiteSpace(smtp.Host))
        {
            throw EmailDeliveryException.Permanent(
                "smtp.invalid_configuration",
                "Email:Smtp:Host is not configured.");
        }

        if (smtp.Port is < 1 or > 65535)
        {
            throw EmailDeliveryException.Permanent(
                "smtp.invalid_configuration",
                "Email:Smtp:Port must be between 1 and 65535.");
        }

        if (smtp.TimeoutSeconds is < 1 or > 120)
        {
            throw EmailDeliveryException.Permanent(
                "smtp.invalid_configuration",
                "Email:Smtp:TimeoutSeconds must be between 1 and 120.");
        }

        var securityOptions = ParseSecurityMode(smtp.SecurityMode);
        var host = smtp.Host.Trim();

        var mime = await _messageFactory.CreateAsync(message, cancellationToken);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(smtp.TimeoutSeconds));
        var attemptToken = timeoutCts.Token;

        using var client = new SmtpClient
        {
            Timeout = smtp.TimeoutSeconds * 1000,
        };

        try
        {
            await client.ConnectAsync(host, smtp.Port, securityOptions, attemptToken);

            if (!string.IsNullOrWhiteSpace(smtp.Username))
            {
                await client.AuthenticateAsync(smtp.Username, smtp.Password ?? string.Empty, attemptToken);
            }

            await client.SendAsync(mime, attemptToken);

            LogSent(message.EmailLogId, message.To.Count, host, smtp.Port, mime.MessageId ?? string.Empty);
            return new EmailTransportResult(mime.MessageId);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            var classified = ClassifyException(ex, cancellationToken);
            LogDeliveryFailed(message.EmailLogId, classified.ErrorCode, classified.IsTransient, classified.SanitizedMessage);
            throw classified;
        }
        finally
        {
            if (client.IsConnected)
            {
                try
                {
                    using var disconnectCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                    await client.DisconnectAsync(quit: true, disconnectCts.Token);
                }
                catch (Exception)
                {
                    // Best-effort QUIT; primary send outcome or failure is already captured.
                }
            }
        }
    }

    internal static SecureSocketOptions ParseSecurityMode(string? securityMode)
    {
        return securityMode?.Trim().ToLowerInvariant() switch
        {
            "starttls" => SecureSocketOptions.StartTls,
            "ssl-on-connect" or "sslonconnect" => SecureSocketOptions.SslOnConnect,
            "none" => SecureSocketOptions.None,
            _ => throw EmailDeliveryException.Permanent(
                "smtp.invalid_configuration",
                "Email:Smtp:SecurityMode must be 'starttls', 'ssl-on-connect', or 'none'."),
        };
    }

    internal static EmailDeliveryException ClassifyException(Exception exception, CancellationToken callerToken = default)
    {
        if (exception is EmailDeliveryException alreadyClassified)
        {
            return alreadyClassified;
        }

        if (exception is OperationCanceledException && !callerToken.IsCancellationRequested)
        {
            return EmailDeliveryException.Transient("smtp.timeout", "SMTP delivery timed out.", exception);
        }

        if (exception is TimeoutException)
        {
            return EmailDeliveryException.Transient("smtp.timeout", "SMTP delivery timed out.", exception);
        }

        if (exception is SslHandshakeException or System.Security.Authentication.AuthenticationException)
        {
            return EmailDeliveryException.Transient(
                "smtp.tls_handshake_failed",
                "TLS handshake with the SMTP server failed.",
                exception);
        }

        if (exception is MailKit.Security.AuthenticationException or SaslException or ServiceNotAuthenticatedException)
        {
            return EmailDeliveryException.Permanent(
                "smtp.auth_failed",
                "SMTP authentication failed.",
                exception);
        }

        if (exception is SmtpCommandException smtpEx)
        {
            return ClassifySmtpCommandException(smtpEx);
        }

        if (exception is SmtpProtocolException or ServiceNotConnectedException)
        {
            return EmailDeliveryException.Transient(
                "smtp.protocol_error",
                "SMTP protocol error while communicating with the server.",
                exception);
        }

        if (exception is SocketException socketEx)
        {
            return EmailDeliveryException.Transient(
                "smtp.network_error",
                $"SMTP network error ({socketEx.SocketErrorCode}).",
                socketEx);
        }

        if (exception is IOException ioEx)
        {
            if (ioEx.InnerException is SocketException innerSocket)
            {
                return EmailDeliveryException.Transient(
                    "smtp.network_error",
                    $"SMTP network error ({innerSocket.SocketErrorCode}).",
                    ioEx);
            }

            if (ioEx.InnerException is TimeoutException)
            {
                return EmailDeliveryException.Transient("smtp.timeout", "SMTP delivery timed out.", ioEx);
            }

            return EmailDeliveryException.Transient(
                "smtp.io_error",
                "Network I/O error while communicating with the SMTP server.",
                ioEx);
        }

        if (exception is NotSupportedException)
        {
            return EmailDeliveryException.Permanent(
                "smtp.invalid_configuration",
                "SMTP server does not support the configured security or authentication mode.",
                exception);
        }

        if (exception is InvalidOperationException or ArgumentException)
        {
            return EmailDeliveryException.Permanent(
                "smtp.invalid_configuration",
                "SMTP configuration or message parameters are invalid.",
                exception);
        }

        return EmailDeliveryException.Transient(
            "smtp.unexpected_error",
            $"Unexpected SMTP failure ({exception.GetType().Name}).",
            exception);
    }

    private static EmailDeliveryException ClassifySmtpCommandException(SmtpCommandException smtpEx)
    {
        var code = (int)smtpEx.StatusCode;

        if (code is >= 400 and < 500)
        {
            return EmailDeliveryException.Transient(
                "smtp.transient_error",
                $"SMTP temporary failure ({code} {smtpEx.StatusCode}).",
                smtpEx);
        }

        if (smtpEx.StatusCode is SmtpStatusCode.AuthenticationRequired
            or SmtpStatusCode.AuthenticationInvalidCredentials
            or SmtpStatusCode.AuthenticationMechanismTooWeak)
        {
            return EmailDeliveryException.Permanent(
                "smtp.auth_failed",
                $"SMTP authentication rejected ({code}).",
                smtpEx);
        }

        return smtpEx.ErrorCode switch
        {
            SmtpErrorCode.RecipientNotAccepted => EmailDeliveryException.Permanent(
                "smtp.recipient_rejected",
                $"SMTP server rejected a recipient ({code} {smtpEx.StatusCode}).",
                smtpEx),
            SmtpErrorCode.SenderNotAccepted => EmailDeliveryException.Permanent(
                "smtp.sender_rejected",
                $"SMTP server rejected the sender address ({code} {smtpEx.StatusCode}).",
                smtpEx),
            _ => EmailDeliveryException.Permanent(
                "smtp.permanent_error",
                $"SMTP permanent failure ({code} {smtpEx.StatusCode}).",
                smtpEx),
        };
    }

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "Email {EmailLogId} to {RecipientCount} recipient(s) sent via SMTP ({Host}:{Port}) | MessageId {MessageId}")]
    private partial void LogSent(Guid emailLogId, int recipientCount, string host, int port, string messageId);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Email {EmailLogId} SMTP delivery failed ({ErrorCode}, Transient={IsTransient}): {Reason}")]
    private partial void LogDeliveryFailed(Guid emailLogId, string errorCode, bool isTransient, string reason);
}
