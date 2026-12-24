namespace FleetSync.Modules.Email.Domain;

// Sent/configured as kebab-case strings (docs/design/email-module-plan.md §4.1).
// EmailDeliveryStatus is public in FleetSync.Modules.Email.Contracts because callers observe it.

internal enum EmailTransportMode
{
    Pickup,
    Smtp,
}

internal enum SmtpSecurityMode
{
    StartTls,
    SslOnConnect,
    None,
}
