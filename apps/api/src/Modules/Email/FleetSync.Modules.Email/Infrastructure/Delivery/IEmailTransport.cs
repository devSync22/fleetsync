namespace FleetSync.Modules.Email.Infrastructure.Delivery;

/// <summary>Outcome returned by an <see cref="IEmailTransport"/> after accepting a message for delivery.</summary>
internal sealed record EmailTransportResult(string? ProviderMessageId);

/// <summary>
/// Internal delivery transport abstraction (<see cref="PickupEmailTransport"/> in Development/Testing,
/// <see cref="MailKitSmtpTransport"/> in production).
/// </summary>
internal interface IEmailTransport
{
    Task<EmailTransportResult> SendAsync(EmailDispatchMessage message, CancellationToken cancellationToken = default);
}
