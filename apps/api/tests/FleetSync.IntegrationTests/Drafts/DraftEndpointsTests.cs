using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FleetSync.Application.Drafts;
using FleetSync.Application.Security;
using FleetSync.IntegrationTests.Auth;
using FleetSync.Modules.Auth.Domain;
using FleetSync.Modules.Auth.Infrastructure.Security;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace FleetSync.IntegrationTests.Drafts;

/// <summary>
/// The notification draft endpoint: it doesn't exist with Drafts:Enabled off (404), and with it on it serves
/// only the seeded test accounts (…@fleetsync.local); a real account gets 403.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class DraftEndpointsTests(AuthApiFactory factory)
{
    private const string NotificationTest = "/api/notifications/dev/test";

    [Theory]
    [InlineData(NotificationTest)]
    public async Task Draft_endpoints_do_not_exist_when_drafts_are_off(string url)
    {
        using var client = Client(factory, seeded: true);

        using var response = await client.PostAsJsonAsync(url, new { });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData(NotificationTest)]
    public async Task Draft_endpoints_refuse_real_accounts_when_drafts_are_on(string url)
    {
        await using var drafts = DraftsOn();
        using var client = Client(drafts, seeded: false);

        using var response = await client.PostAsJsonAsync(url, new { });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Seeded_account_gets_a_sample_notification_when_drafts_are_on()
    {
        await using var drafts = DraftsOn();
        using var client = Client(drafts, seeded: true);

        using var response = await client.PostAsJsonAsync(NotificationTest, new { });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task A_sample_chat_message_opens_the_room_the_caller_names()
    {
        await using var drafts = DraftsOn();
        using var client = Client(drafts, seeded: true);

        using var response = await client.PostAsJsonAsync(NotificationTest, new { type = "chat-message", orderNumber = "ORD-1031" });
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);

        var inbox = await AuthTestHelpers.ReadJsonAsync(await client.GetAsync("/api/notifications"));
        var sample = Assert.Single(inbox.GetProperty("items").EnumerateArray());
        Assert.Equal("chat-message", sample.GetProperty("type").GetString());
        Assert.Equal("ORD-1031", sample.GetProperty("data").GetProperty("orderNumber").GetString());
    }

    [Theory]
    [InlineData("driver@fleetsync.local", true)]
    [InlineData("Driver@FleetSync.Local", true)]
    [InlineData("driver@example.com", false)]
    [InlineData("driver@fleetsync.local.example.com", false)]
    [InlineData("fleetsync.local@example.com", false)]
    [InlineData(null, false)]
    public void Only_the_seeded_domain_counts_as_a_sample_account(string? email, bool expected) =>
        Assert.Equal(expected, DraftsOptions.IsSampleAccount(email));

    private WebApplicationFactory<Program> DraftsOn() =>
        factory.WithWebHostBuilder(builder => builder.UseSetting("Drafts:Enabled", "true"));

    /// <summary>A driver token (a chat role); only the token is checked, so no account row is needed.</summary>
    private HttpClient Client(WebApplicationFactory<Program> host, bool seeded)
    {
        var id = Guid.CreateVersion7();
        var email = seeded ? $"driver-{id:N}@{DraftsOptions.SampleAccountEmailDomain}" : $"driver-{id:N}@example.com";
        var issuer = factory.Services.GetRequiredService<AccessTokenIssuer>();
        var user = new ApplicationUser { Id = id, Email = email, FullName = "Draft Test Driver" };
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", issuer.Issue(user, [FleetSyncRoles.Driver]).Token);
        return client;
    }
}
