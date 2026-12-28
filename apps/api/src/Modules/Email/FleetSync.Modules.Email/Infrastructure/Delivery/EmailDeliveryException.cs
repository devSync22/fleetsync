namespace FleetSync.Modules.Email.Infrastructure.Delivery;

/// <summary>
/// Classified email delivery failure returned from <see cref="IEmailTransport"/> and MIME message construction.
/// <see cref="IsTransient"/> separates retryable errors (network/socket failures, timeouts, TLS handshake failures,
/// SMTP 4xx, protocol interruptions) from permanent failures (authentication errors, SMTP 5xx, invalid configuration).
/// Error codes and messages are sanitized so credentials, bodies, tokens, and Bcc recipients never leak.
/// </summary>
internal sealed class EmailDeliveryException : Exception
{
    public EmailDeliveryException(
        string errorCode,
        string sanitizedMessage,
        bool isTransient,
        Exception? innerException = null)
        : base(sanitizedMessage, innerException)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(errorCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(sanitizedMessage);

        ErrorCode = errorCode;
        SanitizedMessage = sanitizedMessage;
        IsTransient = isTransient;
    }

    public string ErrorCode { get; }

    public string SanitizedMessage { get; }

    public bool IsTransient { get; }

    public static EmailDeliveryException Transient(string errorCode, string sanitizedMessage, Exception? innerException = null) =>
        new(errorCode, sanitizedMessage, isTransient: true, innerException);

    public static EmailDeliveryException Permanent(string errorCode, string sanitizedMessage, Exception? innerException = null) =>
        new(errorCode, sanitizedMessage, isTransient: false, innerException);
}
