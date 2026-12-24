using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using FleetSync.Modules.Auth.Application.Abstractions;
using FleetSync.Modules.Auth.Infrastructure.Persistence;
using FleetSync.Modules.Chat.Infrastructure.Persistence;
using FleetSync.Modules.Notifications.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FleetSync.IntegrationTests.Auth;

/// <summary>
/// Runs the real API in memory against the test PostgreSQL database.
/// Emails are captured instead of logged so tests can follow the emailed links.
/// </summary>
public sealed class AuthApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly string _documentsPath =
        Path.Combine(Path.GetTempPath(), "fleetsync-tests", Guid.NewGuid().ToString("N"));

    internal CapturingEmailSender Emails { get; } = new();

    /// <summary>Emails sent by the Orders module (quotations).</summary>
    internal Orders.CapturingOrderEmailSender OrderEmails { get; } = new();

    /// <summary>Pushes the delivery worker hands to Expo, captured instead of sent.</summary>
    internal Notifications.CapturingPushClient Pushes { get; } = new();

    /// <summary>Where the Email module's Pickup transport writes its .eml files during tests.</summary>
    internal string EmailPickupPath => Path.Combine(_documentsPath, "emails");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Fails before the host starts if the database isn't a disposable one.
        TestDatabase.GetConnectionString();

        // "Testing" skips Development-only behaviour such as the dev admin seeder.
        builder.UseEnvironment("Testing");
        builder.UseSetting("Auth:Jwt:SigningKey", "integration-tests-only-signing-key-0123456789");
        builder.UseSetting("Auth:Documents:StoragePath", _documentsPath);
        // Tests send many requests from one "IP"; keep the limiter out of the way.
        builder.UseSetting("Auth:RateLimiting:PermitLimit", "100000");
        // Never call Expo from tests, even if the fake below were removed.
        builder.UseSetting("Push:Enabled", "false");
        // Pickup is already the default; pinned here so a machine-level Email__Transport=smtp never makes tests send mail.
        builder.UseSetting("Email:Transport", "Pickup");
        // .eml files and the attachment spool go to the temp folder, never App_Data under the API project.
        builder.UseSetting("Email:PickupDirectory", EmailPickupPath);
        builder.UseSetting("Email:AttachmentSpoolPath", Path.Combine(_documentsPath, "email-spool"));
        // The Email tests run the dispatch worker themselves (EmailTestHelpers.DispatchDueAsync), never on a timer,
        // so a queued email stays queued until a test sends it.
        builder.UseSetting("Email:WorkerEnabled", "false");
        // The tests run the quotation expiry job themselves (QuotationExpiryRunner), never on a timer.
        builder.UseSetting("Orders:QuotationExpiry:Enabled", "false");
        // PayHere sandbox-style test values (not a real merchant); notify tests sign their forms with them.
        builder.UseSetting("Payments:PayHere:MerchantId", Payments.PaymentTestHelpers.MerchantId);
        builder.UseSetting("Payments:PayHere:MerchantSecret", Payments.PaymentTestHelpers.MerchantSecret);
        builder.UseSetting("Payments:NotifyPermitLimit", "100000");
        // The invoice tests run the backfill themselves (InvoiceIssuer.IssueMissingAsync), not at startup during migration.
        builder.UseSetting("Payments:Invoice:BackfillOnStartup", "false");
        builder.UseSetting("Payments:Invoice:CompanyName", "FleetSync Test Logistics");

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IEmailSender>();
            services.AddSingleton<IEmailSender>(Emails);
            services.RemoveAll<Modules.Orders.Application.Abstractions.IOrderEmailSender>();
            services.AddSingleton<Modules.Orders.Application.Abstractions.IOrderEmailSender>(OrderEmails);
            services.RemoveAll<Modules.Notifications.Infrastructure.Push.IExpoPushClient>();
            services.AddSingleton<Modules.Notifications.Infrastructure.Push.IExpoPushClient>(Pushes);
            // Delivery photos go to the temp folder (outside Development the real draft store refuses, DI-44).
            services.RemoveAll<Modules.Trips.Application.ProofsOfDelivery.ITripEvidenceStore>();
            services.AddSingleton<Modules.Trips.Application.ProofsOfDelivery.ITripEvidenceStore>(
                new Modules.Trips.Infrastructure.Drafts.DraftTripEvidenceStore(Path.Combine(_documentsPath, "trip-evidence"), isAvailable: true));
        });
    }

    /// <summary>
    /// A client whose base address is https, so the Secure refresh cookie is
    /// stored and sent back like a browser would.
    /// </summary>
    public HttpClient CreateBrowserClient() =>
        CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });

    /// <summary>A client that identifies itself as the mobile app.</summary>
    public HttpClient CreateMobileClient()
    {
        var client = CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = false,
        });
        client.DefaultRequestHeaders.Add("X-Client-Type", "mobile");
        return client;
    }

    /// <summary>Reads the database directly, for asserting on rows the API doesn't expose.</summary>
    internal async Task<T> QueryAsync<T>(Func<AuthDbContext, Task<T>> query)
    {
        await using var scope = Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<AuthDbContext>());
    }

    public async Task InitializeAsync()
    {
        // Each module has its own DbContext, schema and migrations history (ADR-0002), so each is migrated here.
        await using var scope = Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AuthDbContext>().Database.MigrateAsync();
        // Every module's tables, so module tests can share this one fixture.
        await scope.ServiceProvider.GetRequiredService<NotificationsDbContext>().Database.MigrateAsync();
        await scope.ServiceProvider.GetRequiredService<ChatDbContext>().Database.MigrateAsync();
        await scope.ServiceProvider.GetRequiredService<Modules.Orders.Infrastructure.Persistence.OrdersDbContext>().Database.MigrateAsync();
        await scope.ServiceProvider.GetRequiredService<Modules.Fleet.Infrastructure.Persistence.FleetDbContext>().Database.MigrateAsync();
        await scope.ServiceProvider.GetRequiredService<Modules.Trips.Infrastructure.Persistence.TripsDbContext>().Database.MigrateAsync();
        await scope.ServiceProvider.GetRequiredService<Modules.Email.Infrastructure.Persistence.EmailDbContext>().Database.MigrateAsync();
        await scope.ServiceProvider.GetRequiredService<Modules.Reports.Infrastructure.Persistence.ReportsDbContext>().Database.MigrateAsync();
        await scope.ServiceProvider.GetRequiredService<Modules.Payments.Infrastructure.Persistence.PaymentsDbContext>().Database.MigrateAsync();
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();

        if (Directory.Exists(_documentsPath))
        {
            Directory.Delete(_documentsPath, recursive: true);
        }
    }
}

/// <summary>Keeps sent emails in memory and extracts the token from their links.</summary>
internal sealed partial class CapturingEmailSender : IEmailSender
{
    private readonly ConcurrentQueue<EmailMessage> _sent = new();

    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        _sent.Enqueue(message);
        return Task.CompletedTask;
    }

    /// <summary>The token in the newest email to <paramref name="to"/> whose subject contains the text.</summary>
    public string LatestToken(string to, string subjectContains)
    {
        var message = _sent.Reverse().FirstOrDefault(m =>
            m.To.Equals(to, StringComparison.OrdinalIgnoreCase)
            && m.Subject.Contains(subjectContains, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"No \"{subjectContains}\" email was sent to {to}.");

        return Uri.UnescapeDataString(TokenPattern().Match(message.Body).Groups[1].Value);
    }

    public bool HasEmail(string to, string subjectContains) =>
        _sent.Any(m => m.To.Equals(to, StringComparison.OrdinalIgnoreCase)
                       && m.Subject.Contains(subjectContains, StringComparison.OrdinalIgnoreCase));

    [GeneratedRegex(@"token=([A-Za-z0-9_\-%]+)")]
    private static partial Regex TokenPattern();
}
