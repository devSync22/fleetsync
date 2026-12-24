using System.Net.Http.Json;
using System.Text.Json;
using FleetSync.IntegrationTests.Auth;
using FleetSync.Modules.Email.Contracts;
using FleetSync.Modules.Email.Domain;
using FleetSync.Modules.Email.Infrastructure.Delivery;
using FleetSync.Modules.Email.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace FleetSync.IntegrationTests.Email;

/// <summary>Shared steps for the Email API tests.</summary>
internal static class EmailTestHelpers
{
    /// <summary>A correlation id no other test uses, so a list filtered by it only finds this test's emails.</summary>
    public static string UniqueCorrelation() => $"T-{Guid.NewGuid():N}";

    /// <summary>A plain JSON send request to one recipient.</summary>
    public static object Message(string correlationId, string? idempotencyKey = null, object[]? attachments = null) => new
    {
        to = new[] { new { email = "kasun@example.lk", displayName = "Kasun Perera" } },
        subject = $"Trip assigned {correlationId}",
        textBody = "Trip TRP-2208 has been assigned to you.",
        sourceModule = "Trips",
        correlationType = "Trip",
        correlationId,
        idempotencyKey,
        attachments,
    };

    /// <summary>Queues an email through the API and returns its log id.</summary>
    public static async Task<Guid> SendAsync(HttpClient admin, string correlationId, object[]? attachments = null)
    {
        var response = await admin.PostAsJsonAsync("/api/emails", Message(correlationId, attachments: attachments));
        var body = await AuthTestHelpers.ReadJsonAsync(response);
        return body.GetProperty("emailLogId").GetGuid();
    }

    public static async Task<JsonElement> GetAsync(HttpClient admin, Guid id) =>
        await AuthTestHelpers.ReadJsonAsync(await admin.GetAsync($"/api/emails/{id}"));

    /// <summary>
    /// Runs the dispatch worker until nothing due is left (the factory keeps its timer off).
    /// Repeats because one batch is limited, and earlier runs may have left emails in the shared database.
    /// </summary>
    public static async Task DispatchDueAsync(AuthApiFactory factory)
    {
        var worker = factory.Services.GetServices<IHostedService>().OfType<EmailDispatchWorker>().Single();
        for (var round = 0; round < 50 && await worker.ProcessDueBatchAsync(CancellationToken.None) > 0; round++)
        {
        }
    }

    /// <summary>Saves an email that has already failed for good, as the worker leaves it after its last attempt.</summary>
    public static async Task<Guid> SaveFailedEmailAsync(AuthApiFactory factory, string correlationId)
    {
        var now = DateTimeOffset.UtcNow;
        var log = EmailLog.Create(
            fromAddress: "noreply@fleetsync.local",
            fromName: "FleetSync",
            replyToAddress: null,
            toAddresses: [new EmailRecipient("kasun@example.lk", "Kasun Perera")],
            ccAddresses: null,
            bccAddresses: null,
            subject: $"Failed {correlationId}",
            textBody: "Body",
            htmlBody: null,
            templateKey: null,
            templateData: null,
            redactBodyInLog: false,
            sourceModule: "Trips",
            correlationType: "Trip",
            correlationId: correlationId,
            requestedByUserId: null,
            idempotencyKey: null,
            maxAttempts: 1,
            now: now);
        log.ClaimForSending(now);
        log.RecordFailure("smtp.rejected", "Mailbox unavailable.", isTransient: false, now, now);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<EmailDbContext>();
        db.EmailLogs.Add(log);
        await db.SaveChangesAsync();
        return log.Id;
    }

    /// <summary>The .eml file the Pickup transport wrote for the subject, or null.</summary>
    public static string? FindPickupFile(AuthApiFactory factory, string subjectContains) =>
        Directory.Exists(factory.EmailPickupPath)
            ? Directory.EnumerateFiles(factory.EmailPickupPath, "*.eml")
                .FirstOrDefault(path => File.ReadAllText(path).Contains(subjectContains, StringComparison.Ordinal))
            : null;
}
