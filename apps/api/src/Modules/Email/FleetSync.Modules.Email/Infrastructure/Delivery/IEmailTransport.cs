namespace FleetSync.Modules.Email.Infrastructure.Delivery;

/// <summary>Outcome returned by an <see cref="IEmailTransport"/> after accepting a message for delivery.</summary>
internal sealed record EmailTransportResult(string? ProviderMessageId);

/// <summary>
/// Internal delivery transport abstraction (pickup folder in Development/Testing, MailKit SMTP in Step 4).
/// </summary>
internal interface IEmailTransport
{
    Task<EmailTransportResult> SendAsync(EmailDispatchMessage message, CancellationToken cancellationToken = default);
}
