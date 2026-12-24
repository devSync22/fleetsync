using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;
using MimeKit;

namespace FleetSync.Modules.Email;

/// <summary>Settings from the "Email" configuration section (docs/design/email-module-plan.md §4).</summary>
internal sealed class EmailOptions
{
    public const string SectionName = "Email";

    [Required]
    public string Transport { get; set; } = "Pickup";

    /// <summary>Allows disabling background polling in tests that verify queued state before dispatch.</summary>
    public bool WorkerEnabled { get; set; } = true;

    [Required]
    public string PickupDirectory { get; set; } = "App_Data/dev-emails";

    [Required]
    public string AttachmentSpoolPath { get; set; } = "App_Data/email-spool";

    [Required]
    [EmailAddress]
    public string FromAddress { get; set; } = "noreply@fleetsync.local";

    public string FromName { get; set; } = "FleetSync";

    public string? ReplyToAddress { get; set; }

    [Required]
    public SmtpOptions Smtp { get; set; } = new();

    [Required]
    public EmailRetryOptions Retry { get; set; } = new();

    [Required]
    public EmailLimitOptions Limits { get; set; } = new();
}

internal sealed class SmtpOptions
{
    public string Host { get; set; } = string.Empty;

    [Range(1, 65535)]
    public int Port { get; set; } = 587;

    [Required]
    public string SecurityMode { get; set; } = "starttls";

    public string? Username { get; set; }

    public string? Password { get; set; }

    [Range(1, 120)]
    public int TimeoutSeconds { get; set; } = 30;
}

internal sealed class EmailRetryOptions
{
    [Range(1, 20)]
    public int MaxAttempts { get; set; } = 4;

    [Range(1, 3600)]
    public int BaseDelaySeconds { get; set; } = 30;

    [Range(1, 3600)]
    public int PollIntervalSeconds { get; set; } = 15;

    [Range(1, 500)]
    public int BatchSize { get; set; } = 20;
}

internal sealed class EmailLimitOptions
{
    [Range(1, 1000)]
    public int MaxRecipientsPerMessage { get; set; } = 50;

    [Range(0, 50)]
    public int MaxAttachmentsPerMessage { get; set; } = 5;

    [Range(1, 104_857_600)]
    public long MaxAttachmentSizeBytes { get; set; } = 5 * 1024 * 1024;

    [Range(1, 209_715_200)]
    public long MaxTotalAttachmentSizeBytes { get; set; } = 10 * 1024 * 1024;
}

internal sealed class EmailOptionsValidator : IValidateOptions<EmailOptions>
{
    public ValidateOptionsResult Validate(string? name, EmailOptions options)
    {
        var failures = new List<string>();

        var transport = options.Transport?.Trim();
        var isPickup = string.Equals(transport, "pickup", StringComparison.OrdinalIgnoreCase);
        var isSmtp = string.Equals(transport, "smtp", StringComparison.OrdinalIgnoreCase);

        if (!isPickup && !isSmtp)
        {
            failures.Add("Email:Transport must be 'Pickup' or 'Smtp'.");
        }

        if (isPickup && string.IsNullOrWhiteSpace(options.PickupDirectory))
        {
            failures.Add("Email:PickupDirectory must not be blank when Email:Transport is 'Pickup'.");
        }

        if (string.IsNullOrWhiteSpace(options.AttachmentSpoolPath))
        {
            failures.Add("Email:AttachmentSpoolPath must not be blank.");
        }

        if (string.IsNullOrWhiteSpace(options.FromAddress) || !MailboxAddress.TryParse(options.FromAddress, out _))
        {
            failures.Add("Email:FromAddress must be a valid email address.");
        }

        if (!string.IsNullOrWhiteSpace(options.ReplyToAddress) && !MailboxAddress.TryParse(options.ReplyToAddress, out _))
        {
            failures.Add("Email:ReplyToAddress must be a valid email address when configured.");
        }

        if (options.Smtp is null)
        {
            failures.Add("Email:Smtp configuration section is required.");
        }
        else
        {
            if (isSmtp && string.IsNullOrWhiteSpace(options.Smtp.Host))
            {
                failures.Add("Email:Smtp:Host must be set when Email:Transport is 'Smtp'.");
            }

            if (options.Smtp.Port is < 1 or > 65535)
            {
                failures.Add("Email:Smtp:Port must be between 1 and 65535.");
            }

            if (options.Smtp.TimeoutSeconds is < 1 or > 120)
            {
                failures.Add("Email:Smtp:TimeoutSeconds must be between 1 and 120.");
            }

            var securityMode = options.Smtp.SecurityMode?.Trim();
            if (!IsSupportedSecurityMode(securityMode))
            {
                failures.Add("Email:Smtp:SecurityMode must be 'starttls', 'ssl-on-connect', or 'none'.");
            }
        }

        if (options.Retry is null)
        {
            failures.Add("Email:Retry configuration section is required.");
        }
        else
        {
            if (options.Retry.MaxAttempts < 1)
            {
                failures.Add("Email:Retry:MaxAttempts must be at least 1.");
            }

            if (options.Retry.BaseDelaySeconds < 1)
            {
                failures.Add("Email:Retry:BaseDelaySeconds must be at least 1.");
            }

            if (options.Retry.PollIntervalSeconds < 1)
            {
                failures.Add("Email:Retry:PollIntervalSeconds must be at least 1.");
            }

            if (options.Retry.BatchSize < 1)
            {
                failures.Add("Email:Retry:BatchSize must be at least 1.");
            }
        }

        if (options.Limits is null)
        {
            failures.Add("Email:Limits configuration section is required.");
        }
        else
        {
            if (options.Limits.MaxRecipientsPerMessage < 1)
            {
                failures.Add("Email:Limits:MaxRecipientsPerMessage must be at least 1.");
            }

            if (options.Limits.MaxAttachmentsPerMessage < 0)
            {
                failures.Add("Email:Limits:MaxAttachmentsPerMessage must be 0 or greater.");
            }

            if (options.Limits.MaxAttachmentSizeBytes < 1)
            {
                failures.Add("Email:Limits:MaxAttachmentSizeBytes must be at least 1.");
            }

            if (options.Limits.MaxTotalAttachmentSizeBytes < options.Limits.MaxAttachmentSizeBytes)
            {
                failures.Add("Email:Limits:MaxTotalAttachmentSizeBytes must be greater than or equal to MaxAttachmentSizeBytes.");
            }
        }

        return failures.Count > 0 ? ValidateOptionsResult.Fail(failures) : ValidateOptionsResult.Success;
    }

    private static bool IsSupportedSecurityMode(string? mode) =>
        string.Equals(mode, "starttls", StringComparison.OrdinalIgnoreCase)
        || string.Equals(mode, "ssl-on-connect", StringComparison.OrdinalIgnoreCase)
        || string.Equals(mode, "sslonconnect", StringComparison.OrdinalIgnoreCase)
        || string.Equals(mode, "none", StringComparison.OrdinalIgnoreCase);
}
