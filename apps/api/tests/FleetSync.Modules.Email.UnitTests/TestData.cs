using FleetSync.Modules.Email.Contracts;
using FleetSync.Modules.Email.Domain;
using Microsoft.Extensions.Hosting.Internal;

namespace FleetSync.Modules.Email.UnitTests;

internal static class TestData
{
    public static readonly DateTimeOffset Now = new(2026, 12, 24, 9, 30, 0, TimeSpan.Zero);

    public static EmailLog NewLog(int maxAttempts = 3, bool redact = false, DateTimeOffset? now = null) =>
        EmailLog.Create(
            fromAddress: "noreply@fleetsync.local",
            fromName: "FleetSync",
            replyToAddress: null,
            toAddresses: [new EmailRecipient("kasun@example.lk", "Kasun Perera")],
            ccAddresses: null,
            bccAddresses: null,
            subject: "Trip assigned: TRP-2208",
            textBody: "Trip TRP-2208 for order ORD-1053 has been assigned.",
            htmlBody: "<p>Trip TRP-2208</p>",
            templateKey: null,
            templateData: new Dictionary<string, string> { ["tripNumber"] = "TRP-2208" },
            redactBodyInLog: redact,
            sourceModule: "Trips",
            correlationType: "Trip",
            correlationId: "TRP-2208",
            requestedByUserId: null,
            idempotencyKey: null,
            maxAttempts: maxAttempts,
            now: now ?? Now);

    /// <summary>A fresh, empty folder under the temp directory; the caller deletes it.</summary>
    public static string TempFolder()
    {
        var path = Path.Combine(Path.GetTempPath(), "fleetsync-email-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    public static HostingEnvironment Environment(string contentRoot) =>
        new() { EnvironmentName = "Production", ContentRootPath = contentRoot, ApplicationName = "FleetSync.Api" };
}
