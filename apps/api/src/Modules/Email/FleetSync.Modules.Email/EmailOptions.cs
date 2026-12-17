namespace FleetSync.Modules.Email;

/// <summary>Settings from the "Email" configuration section (docs/email-management-system.md §4).</summary>
internal sealed class EmailOptions
{
    public const string SectionName = "Email";

    public string Transport { get; set; } = "pickup";

    public string PickupDirectory { get; set; } = "App_Data/dev-emails";

    public string AttachmentSpoolPath { get; set; } = "App_Data/email-spool";

    public string FromAddress { get; set; } = "noreply@fleetsync.local";

    public string FromName { get; set; } = "FleetSync";

    public string? ReplyToAddress { get; set; }

    public SmtpOptions Smtp { get; set; } = new();

    public EmailRetryOptions Retry { get; set; } = new();

    public EmailLimitOptions Limits { get; set; } = new();
}

internal sealed class SmtpOptions
{
    public string Host { get; set; } = string.Empty;

    public int Port { get; set; } = 587;

    public string SecurityMode { get; set; } = "starttls";

    public string? Username { get; set; }

    public string? Password { get; set; }

    public int TimeoutSeconds { get; set; } = 30;
}

internal sealed class EmailRetryOptions
{
    public int MaxAttempts { get; set; } = 4;

    public int BaseDelaySeconds { get; set; } = 30;

    public int PollIntervalSeconds { get; set; } = 15;

    public int BatchSize { get; set; } = 20;
}

internal sealed class EmailLimitOptions
{
    public int MaxRecipientsPerMessage { get; set; } = 50;

    public int MaxAttachmentsPerMessage { get; set; } = 5;

    public long MaxAttachmentSizeBytes { get; set; } = 5 * 1024 * 1024;

    public long MaxTotalAttachmentSizeBytes { get; set; } = 10 * 1024 * 1024;
}
