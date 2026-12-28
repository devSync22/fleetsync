using System.Text.Json;
using System.Text.Json.Serialization;
using FleetSync.Modules.Email.Contracts;
using FleetSync.Modules.Email.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FleetSync.Modules.Email.Infrastructure.Persistence.Configurations;

internal static class EmailRecipientsJson
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static string Serialize(IReadOnlyList<EmailRecipient>? recipients)
    {
        if (recipients is null || recipients.Count == 0)
        {
            return "[]";
        }

        var items = new EmailRecipientPayload[recipients.Count];
        for (var i = 0; i < recipients.Count; i++)
        {
            items[i] = new EmailRecipientPayload(recipients[i].Email, recipients[i].DisplayName);
        }

        return JsonSerializer.Serialize(items, Options);
    }

    public static IReadOnlyList<EmailRecipient> Deserialize(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        var items = JsonSerializer.Deserialize<EmailRecipientPayload[]>(json, Options);
        if (items is null || items.Length == 0)
        {
            return [];
        }

        var recipients = new EmailRecipient[items.Length];
        for (var i = 0; i < items.Length; i++)
        {
            recipients[i] = new EmailRecipient(items[i].Email, items[i].Name);
        }

        return recipients;
    }

    private sealed record EmailRecipientPayload(string Email, string? Name);
}

internal static class EmailTemplateDataJson
{
    public static string? Serialize(IReadOnlyDictionary<string, string>? data) =>
        data is null ? null : JsonSerializer.Serialize(data, JsonSerializerOptions.Web);

    public static IReadOnlyDictionary<string, string>? Deserialize(string? json) =>
        string.IsNullOrWhiteSpace(json)
            ? null
            : JsonSerializer.Deserialize<Dictionary<string, string>>(json, JsonSerializerOptions.Web);
}

/// <summary>email."EmailLogs" configuration (docs/design/email-module-plan.md §5).</summary>
internal sealed class EmailLogConfiguration : IEntityTypeConfiguration<EmailLog>
{
    private static readonly ValueComparer<IReadOnlyList<EmailRecipient>> RecipientListComparer = new(
        (a, b) => EmailRecipientsJson.Serialize(a) == EmailRecipientsJson.Serialize(b),
        list => EmailRecipientsJson.Serialize(list).GetHashCode(StringComparison.Ordinal),
        list => EmailRecipientsJson.Deserialize(EmailRecipientsJson.Serialize(list)));

    private static readonly ValueComparer<IReadOnlyDictionary<string, string>?> TemplateDataComparer = new(
        (a, b) => EmailTemplateDataJson.Serialize(a) == EmailTemplateDataJson.Serialize(b),
        data => (EmailTemplateDataJson.Serialize(data) ?? string.Empty).GetHashCode(StringComparison.Ordinal),
        data => EmailTemplateDataJson.Deserialize(EmailTemplateDataJson.Serialize(data)));

    public void Configure(EntityTypeBuilder<EmailLog> builder)
    {
        builder.ToTable("EmailLogs", table =>
        {
            // Stored enum strings use EF Core's Enum.ToString() names (DI-14), matching all sibling modules.
            table.HasCheckConstraint(
                "CK_EmailLogs_Status",
                $"\"Status\" IN ('{nameof(EmailDeliveryStatus.Queued)}', '{nameof(EmailDeliveryStatus.Sending)}', '{nameof(EmailDeliveryStatus.Retrying)}', '{nameof(EmailDeliveryStatus.Sent)}', '{nameof(EmailDeliveryStatus.Failed)}', '{nameof(EmailDeliveryStatus.Cancelled)}')");
            table.HasCheckConstraint(
                "CK_EmailLogs_Attempts",
                "\"AttemptCount\" >= 0 AND \"MaxAttempts\" >= 1");
        });

        builder.HasKey(e => e.Id);

        builder.Property(e => e.FromAddress).HasMaxLength(320).IsRequired();
        builder.Property(e => e.FromName).HasMaxLength(150);
        builder.Property(e => e.ReplyToAddress).HasMaxLength(320);

        builder.Property(e => e.ToAddresses)
            .HasColumnType("jsonb")
            .IsRequired()
            .HasConversion(
                recipients => EmailRecipientsJson.Serialize(recipients),
                json => EmailRecipientsJson.Deserialize(json),
                RecipientListComparer);

        builder.Property(e => e.CcAddresses)
            .HasColumnType("jsonb")
            .HasDefaultValueSql("'[]'::jsonb")
            .IsRequired()
            .HasConversion(
                recipients => EmailRecipientsJson.Serialize(recipients),
                json => EmailRecipientsJson.Deserialize(json),
                RecipientListComparer);

        builder.Property(e => e.BccAddresses)
            .HasColumnType("jsonb")
            .HasDefaultValueSql("'[]'::jsonb")
            .IsRequired()
            .HasConversion(
                recipients => EmailRecipientsJson.Serialize(recipients),
                json => EmailRecipientsJson.Deserialize(json),
                RecipientListComparer);

        builder.Property(e => e.Subject).HasMaxLength(300).IsRequired();
        builder.Property(e => e.TextBody).HasColumnType("text");
        builder.Property(e => e.HtmlBody).HasColumnType("text");
        builder.Property(e => e.TemplateKey).HasMaxLength(100);

        builder.Property(e => e.TemplateData)
            .HasColumnType("jsonb")
            .HasConversion(
                data => EmailTemplateDataJson.Serialize(data),
                json => EmailTemplateDataJson.Deserialize(json),
                TemplateDataComparer);

        builder.Property(e => e.IsBodyRedacted).HasDefaultValue(false);
        builder.Property(e => e.SourceModule).HasMaxLength(50).IsRequired();
        builder.Property(e => e.CorrelationType).HasMaxLength(50);
        builder.Property(e => e.CorrelationId).HasMaxLength(100);
        builder.Property(e => e.IdempotencyKey).HasMaxLength(120);

        builder.Property(e => e.Status).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(e => e.AttemptCount).HasDefaultValue(0);
        builder.Property(e => e.MaxAttempts).HasDefaultValue(EmailLog.DefaultMaxAttempts).HasSentinel(0);

        builder.Property(e => e.ProviderMessageId).HasMaxLength(255);
        builder.Property(e => e.LastErrorCode).HasMaxLength(EmailLog.MaxErrorCodeLength);
        builder.Property(e => e.LastErrorMessage).HasMaxLength(EmailLog.MaxErrorMessageLength);

        // PostgreSQL xmin system column as optimistic concurrency token.
        builder.Property(e => e.Version).IsRowVersion();

        builder.Ignore(e => e.CanRetry);
        builder.Ignore(e => e.CanCancel);

        // Dispatcher poll: find due queued/retrying rows quickly.
        builder.HasIndex(e => new { e.NextRetryAt, e.CreatedAt })
            .HasDatabaseName("IX_EmailLogs_DispatchDue")
            .HasFilter($"\"Status\" IN ('{nameof(EmailDeliveryStatus.Queued)}', '{nameof(EmailDeliveryStatus.Retrying)}')");

        // Admin log list: newest first, filterable by status or module.
        builder.HasIndex(e => new { e.Status, e.CreatedAt, e.Id })
            .HasDatabaseName("IX_EmailLogs_Status_CreatedAt")
            .IsDescending(false, true, true);

        builder.HasIndex(e => new { e.SourceModule, e.CreatedAt })
            .HasDatabaseName("IX_EmailLogs_SourceModule_CreatedAt")
            .IsDescending(false, true);

        // Business correlation lookup (e.g. emails sent for ORD-1053).
        builder.HasIndex(e => new { e.CorrelationType, e.CorrelationId })
            .HasDatabaseName("IX_EmailLogs_Correlation")
            .HasFilter("\"CorrelationType\" IS NOT NULL");

        // Idempotency guard.
        builder.HasIndex(e => e.IdempotencyKey)
            .HasDatabaseName("IX_EmailLogs_IdempotencyKey")
            .IsUnique()
            .HasFilter("\"IdempotencyKey\" IS NOT NULL");

        builder.HasMany(e => e.Attachments)
            .WithOne()
            .HasForeignKey(a => a.EmailLogId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(e => e.Attachments).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

/// <summary>email."EmailAttachments" configuration (docs/design/email-module-plan.md §5).</summary>
internal sealed class EmailAttachmentConfiguration : IEntityTypeConfiguration<EmailAttachment>
{
    public void Configure(EntityTypeBuilder<EmailAttachment> builder)
    {
        builder.ToTable("EmailAttachments", table =>
            table.HasCheckConstraint("CK_EmailAttachments_SizeBytes", "\"SizeBytes\" > 0"));

        builder.HasKey(a => a.Id);

        builder.Property(a => a.FileName).HasMaxLength(255).IsRequired();
        builder.Property(a => a.ContentType).HasMaxLength(120).IsRequired();
        builder.Property(a => a.Sha256Checksum)
            .HasColumnType("character(64)")
            .HasMaxLength(64)
            .IsFixedLength()
            .IsRequired();
        builder.Property(a => a.StorageKey).HasMaxLength(500);

        builder.HasIndex(a => new { a.EmailLogId, a.SortOrder })
            .HasDatabaseName("IX_EmailAttachments_EmailLogId_SortOrder")
            .IsUnique();
    }
}
