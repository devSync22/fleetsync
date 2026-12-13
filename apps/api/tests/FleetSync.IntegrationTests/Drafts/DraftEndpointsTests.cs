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
/// The chat and notification draft endpoints: they don't exist with Drafts:Enabled off (404), and with it on they serve
/// only the seeded test accounts (…@fleetsync.local); a real account gets 403.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class DraftEndpointsTests(AuthApiFactory factory)
{
    private const string ChatJoin = "/api/chat/dev/join";
    private const string NotificationTest = "/api/notifications/dev/test";

    [Theory]
    [InlineData(ChatJoin)]
    [InlineData(NotificationTest)]
    public async Task Draft_endpoints_do_not_exist_when_drafts_are_off(string url)
    {
        using var client = Client(factory, seeded: true);

        using var response = await client.PostAsJsonAsync(url, new { });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData(ChatJoin)]
    [InlineData(NotificationTest)]
    public async Task Draft_endpoints_refuse_real_accounts_when_drafts_are_on(string url)
    {
        await using var drafts = DraftsOn();
        using var client = Client(drafts, seeded: false);

        using var response = await client.PostAsJsonAsync(url, new { });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Seeded_account_joins_the_sample_chat_rooms_when_drafts_are_on()
    {
        await using var drafts = DraftsOn();
        using var client = Client(drafts, seeded: true);

        using var response = await client.PostAsJsonAsync(ChatJoin, new { });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("ORD-DEV-1001", await response.Content.ReadFromJsonAsync<string[]>() ?? []);
    }

    [Fact]
    public async Task Seeded_account_gets_a_sample_notification_when_drafts_are_on()
    {
        await using var drafts = DraftsOn();
        using var client = Client(drafts, seeded: true);

        using var response = await client.PostAsJsonAsync(NotificationTest, new { });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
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
