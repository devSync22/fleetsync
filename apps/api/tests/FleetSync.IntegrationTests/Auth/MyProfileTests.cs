using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using static FleetSync.IntegrationTests.Auth.AuthTestHelpers;

namespace FleetSync.IntegrationTests.Auth;

/// <summary>GET /api/auth/profile: the signed-in user's own account for the Profile &amp; settings page.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class MyProfileTests(AuthApiFactory factory)
{
    [Fact]
    public async Task Signed_in_users_read_their_own_details_and_sign_in_activity()
    {
        var email = UniqueEmail("my-profile");
        await RegisterApprovedCustomerAsync(factory, factory.CreateBrowserClient(), email);
        // A wrong password first, so the activity shows a failed attempt before the successful sign-in.
        await LoginAsync(factory.CreateBrowserClient(), email, "WrongPassword1");
        var client = await SignedInClientAsync(factory, email);

        var profile = await ReadJsonAsync(await client.GetAsync("/api/auth/profile"));

        Assert.Equal(email, profile.GetProperty("email").GetString());
        Assert.Equal("customer", profile.GetProperty("role").GetString());
        Assert.False(string.IsNullOrWhiteSpace(profile.GetProperty("fullName").GetString()));
        Assert.Equal(JsonValueKind.String, profile.GetProperty("memberSince").ValueKind);
        Assert.Equal(JsonValueKind.String, profile.GetProperty("lastSignInAt").ValueKind);
        // The first password was never changed.
        Assert.Equal(JsonValueKind.Null, profile.GetProperty("passwordChangedAt").ValueKind);

        // Newest first: the successful sign-in, then the failed attempt.
        var actions = Actions(profile);
        Assert.Equal(["LOGIN", "LOGIN_FAILED"], actions.Take(2));
    }

    [Fact]
    public async Task Changing_the_password_sets_password_changed_at_and_shows_in_the_activity()
    {
        var email = UniqueEmail("my-profile-password");
        await RegisterApprovedCustomerAsync(factory, factory.CreateBrowserClient(), email);
        var client = await SignedInClientAsync(factory, email);

        var changed = await ReadJsonAsync(await client.PostAsJsonAsync(
            "/api/auth/change-password", new { currentPassword = Password, newPassword = "Fleet2027Pass" }));
        // Changing the password starts a new session for this device; use its access token from here on.
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", changed.GetProperty("accessToken").GetString());

        var profile = await ReadJsonAsync(await client.GetAsync("/api/auth/profile"));

        Assert.Equal(JsonValueKind.String, profile.GetProperty("passwordChangedAt").ValueKind);
        Assert.Equal("PASSWORD_CHANGED", Actions(profile).First());
    }

    [Fact]
    public async Task Activity_only_lists_the_callers_own_account_and_at_most_five_events()
    {
        var email = UniqueEmail("my-profile-own");
        var other = UniqueEmail("my-profile-other");
        await RegisterApprovedCustomerAsync(factory, factory.CreateBrowserClient(), email);
        await RegisterApprovedCustomerAsync(factory, factory.CreateBrowserClient(), other);

        // Six sign-ins on our account, and one on someone else's that must not appear.
        for (var i = 0; i < 6; i++)
        {
            await LoginAsync(factory.CreateBrowserClient(), email);
        }

        await LoginAsync(factory.CreateBrowserClient(), other);
        var client = await SignedInClientAsync(factory, email);

        var profile = await ReadJsonAsync(await client.GetAsync("/api/auth/profile"));
        var events = profile.GetProperty("recentSecurityEvents").EnumerateArray().ToList();

        Assert.Equal(5, events.Count);
        Assert.All(events, e => Assert.Equal("LOGIN", e.GetProperty("action").GetString()));
        // Newest first.
        var times = events.Select(e => e.GetProperty("occurredAt").GetDateTimeOffset()).ToList();
        Assert.Equal(times.OrderByDescending(t => t), times);
    }

    [Fact]
    public async Task Anonymous_callers_are_refused()
    {
        var anonymous = factory.CreateMobileClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/auth/profile")).StatusCode);
    }

    /// <summary>The action names of the profile's recent security events, newest first.</summary>
    private static List<string> Actions(JsonElement profile) =>
        profile.GetProperty("recentSecurityEvents").EnumerateArray()
            .Select(e => e.GetProperty("action").GetString()!)
            .ToList();
}
