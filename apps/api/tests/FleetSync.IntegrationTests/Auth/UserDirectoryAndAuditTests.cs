using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using static FleetSync.IntegrationTests.Auth.AuthTestHelpers;

namespace FleetSync.IntegrationTests.Auth;

/// <summary>GET /api/auth/users and the names, categories and filters on GET /api/auth/audit-log.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class UserDirectoryAndAuditTests(AuthApiFactory factory)
{
    [Fact]
    public async Task Admins_can_list_and_filter_users_with_their_role()
    {
        var email = UniqueEmail("directory");
        await RegisterApprovedCustomerAsync(factory, factory.CreateBrowserClient(), email);
        var admin = await CreateAdminClientAsync(factory);

        var found = await ReadJsonAsync(await admin.GetAsync($"/api/auth/users?search={Uri.EscapeDataString(email)}"));
        var user = Assert.Single(found.GetProperty("items").EnumerateArray());
        Assert.Equal(email, user.GetProperty("email").GetString());
        Assert.Equal("customer", user.GetProperty("role").GetString());
        Assert.True(user.GetProperty("isActive").GetBoolean());

        var drivers = await ReadJsonAsync(await admin.GetAsync($"/api/auth/users?search={Uri.EscapeDataString(email)}&role=driver"));
        Assert.Equal(0, drivers.GetProperty("totalCount").GetInt32());

        var one = await ReadJsonAsync(await admin.GetAsync($"/api/auth/users/{user.GetProperty("id").GetString()}"));
        Assert.Equal(email, one.GetProperty("email").GetString());

        await AssertProblemAsync(await admin.GetAsync($"/api/auth/users/{Guid.NewGuid()}"), HttpStatusCode.NotFound, "user.not_found");
    }

    [Fact]
    public async Task Customers_cannot_list_users()
    {
        var email = UniqueEmail("no-directory");
        await RegisterApprovedCustomerAsync(factory, factory.CreateBrowserClient(), email);
        var customer = await SignedInClientAsync(factory, email);

        Assert.Equal(HttpStatusCode.Forbidden, (await customer.GetAsync("/api/auth/users")).StatusCode);
    }

    [Fact]
    public async Task Audit_entries_carry_names_category_and_result()
    {
        var email = UniqueEmail("audited");
        await RegisterApprovedCustomerAsync(factory, factory.CreateBrowserClient(), email);
        await SignedInClientAsync(factory, email);
        await LoginAsync(factory.CreateBrowserClient(), email, "WrongPassword1");
        var admin = await CreateAdminClientAsync(factory);

        // The customer's own successful sign-in, found by searching their email.
        var signIns = await ReadJsonAsync(await admin.GetAsync(
            $"/api/auth/audit-log?search={Uri.EscapeDataString(email)}&category=sign-in&result=success"));
        var login = signIns.GetProperty("items").EnumerateArray().First(e => e.GetProperty("action").GetString() == "LOGIN");
        Assert.Equal("sign-in", login.GetProperty("category").GetString());
        Assert.True(login.GetProperty("succeeded").GetBoolean());
        Assert.Equal(email, login.GetProperty("userEmail").GetString());
        Assert.Equal("customer", login.GetProperty("userRole").GetString());

        // Only failures with result=failed.
        var failed = await ReadJsonAsync(await admin.GetAsync("/api/auth/audit-log?result=failed&pageSize=100"));
        Assert.All(failed.GetProperty("items").EnumerateArray(), e => Assert.False(e.GetProperty("succeeded").GetBoolean()));

        // One event by id.
        var id = login.GetProperty("id").GetString();
        var single = await ReadJsonAsync(await admin.GetAsync($"/api/auth/audit-log/{id}"));
        Assert.Equal(id, single.GetProperty("id").GetString());
        await AssertProblemAsync(await admin.GetAsync($"/api/auth/audit-log/{Guid.NewGuid()}"), HttpStatusCode.NotFound, "audit.not_found");
    }

    [Fact]
    public async Task Deactivation_events_name_the_account()
    {
        var email = UniqueEmail("subject");
        await RegisterApprovedCustomerAsync(factory, factory.CreateBrowserClient(), email);
        var admin = await CreateAdminClientAsync(factory);
        var users = await ReadJsonAsync(await admin.GetAsync($"/api/auth/users?search={Uri.EscapeDataString(email)}"));
        var userId = users.GetProperty("items")[0].GetProperty("id").GetString();

        (await admin.PutAsJsonAsync($"/api/auth/users/{userId}/status", new { isActive = false })).EnsureSuccessStatusCode();

        var events = await ReadJsonAsync(await admin.GetAsync($"/api/auth/audit-log?userId={userId}&category=accounts"));
        var deactivated = Assert.Single(events.GetProperty("items").EnumerateArray());
        Assert.Equal("ACCOUNT_DEACTIVATED", deactivated.GetProperty("action").GetString());
        Assert.Equal(userId, deactivated.GetProperty("subjectUserId").GetString());
        Assert.Equal("Ayesha Perera", deactivated.GetProperty("userFullName").GetString());
        Assert.Equal("fleet-administrator", deactivated.GetProperty("userRole").GetString());
        Assert.NotEqual(JsonValueKind.Null, deactivated.GetProperty("subjectName").ValueKind);
    }

    [Fact]
    public async Task Invalid_audit_filters_are_validation_errors()
    {
        var admin = await CreateAdminClientAsync(factory);

        var problem = await AssertProblemAsync(
            await admin.GetAsync("/api/auth/audit-log?category=trips&result=maybe"), HttpStatusCode.BadRequest, "validation_failed");
        Assert.True(problem.GetProperty("errors").TryGetProperty("category", out _));
        Assert.True(problem.GetProperty("errors").TryGetProperty("result", out _));
    }
}
