using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FleetSync.IntegrationTests.Auth;
using FleetSync.IntegrationTests.Chat;
using FleetSync.Modules.Auth.Domain;
using FleetSync.Modules.Notifications.Contracts;
using FleetSync.Modules.Notifications.Domain;
using FleetSync.Modules.Notifications.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static FleetSync.IntegrationTests.Auth.AuthTestHelpers;
using static FleetSync.IntegrationTests.Chat.ChatTestHelpers;

namespace FleetSync.IntegrationTests.Notifications;

/// <summary>The notifications REST API end to end (notifications-module-plan.md §4): every route touches only the caller's rows.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class NotificationApiTests(AuthApiFactory factory)
{
    // ---- Inbox -------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("GET", "/api/notifications")]
    [InlineData("POST", "/api/notifications/read")]
    [InlineData("POST", "/api/notifications/devices")]
    [InlineData("GET", "/api/notifications/preferences")]
    public async Task Signed_out_gets_401(string method, string url)
    {
        var response = await factory.CreateClient().SendAsync(new HttpRequestMessage(new HttpMethod(method), url));
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Lists_only_your_own_newest_first_with_the_unread_count()
    {
        var (me, other) = (await CreateUserAsync(factory, AuthRoles.Coordinator), await CreateUserAsync(factory, AuthRoles.Driver));
        await NotifyAsync("First", me.Id);
        await NotifyAsync("Second", me.Id);
        await NotifyAsync("Not yours", other.Id);
        await NotifyAsync("Third", me.Id);

        var page = await GetJsonAsync(me, "/api/notifications");

        Assert.Equal(["Third", "Second", "First"], Titles(page));
        Assert.Equal(3, page.GetProperty("totalCount").GetInt32());
        Assert.Equal(3, page.GetProperty("unreadCount").GetInt32());
        Assert.Equal("trip-assigned", page.GetProperty("items")[0].GetProperty("type").GetString());
    }

    [Fact]
    public async Task Pages_default_to_20_and_cap_at_100()
    {
        var me = await CreateUserAsync(factory, AuthRoles.Customer);
        foreach (var title in new[] { "A", "B", "C" })
        {
            await NotifyAsync(title, me.Id);
        }

        Assert.Equal(20, (await GetJsonAsync(me, "/api/notifications")).GetProperty("pageSize").GetInt32());
        Assert.Equal(100, (await GetJsonAsync(me, "/api/notifications?pageSize=500")).GetProperty("pageSize").GetInt32());
        Assert.Equal(["A"], Titles(await GetJsonAsync(me, "/api/notifications?page=2&pageSize=2")));
    }

    [Fact]
    public async Task Marking_read_changes_only_your_own_and_ignores_someone_elses_ids()
    {
        var (me, other) = (await CreateUserAsync(factory, AuthRoles.Coordinator), await CreateUserAsync(factory, AuthRoles.Driver));
        var mine = await NotifyAsync("Mine", me.Id);
        await NotifyAsync("Still unread", me.Id);
        var theirs = await NotifyAsync("Theirs", other.Id);

        var response = await me.Client.PostAsJsonAsync("/api/notifications/read", new { ids = new[] { mine, theirs } });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.NotNull(await ReadAtAsync(mine));
        Assert.Null(await ReadAtAsync(theirs));
        Assert.Equal(["Still unread"], Titles(await GetJsonAsync(me, "/api/notifications?unreadOnly=true")));
        Assert.Equal(1, (await GetJsonAsync(other, "/api/notifications")).GetProperty("unreadCount").GetInt32());
    }

    [Fact]
    public async Task Marking_read_again_keeps_the_first_read_time()
    {
        var me = await CreateUserAsync(factory, AuthRoles.Coordinator);
        var id = await NotifyAsync("Once", me.Id);

        await me.Client.PostAsJsonAsync("/api/notifications/read", new { ids = new[] { id } });
        var first = await ReadAtAsync(id);
        await me.Client.PostAsJsonAsync("/api/notifications/read", new { all = true });

        Assert.Equal(first, await ReadAtAsync(id));
    }

    [Fact]
    public async Task Mark_all_read_leaves_other_users_unread()
    {
        var (me, other) = (await CreateUserAsync(factory, AuthRoles.Mechanic), await CreateUserAsync(factory, AuthRoles.Driver));
        await NotifyAsync("One", me.Id);
        await NotifyAsync("Two", me.Id);
        await NotifyAsync("Theirs", other.Id);

        Assert.Equal(HttpStatusCode.NoContent, (await me.Client.PostAsJsonAsync("/api/notifications/read", new { all = true })).StatusCode);

        Assert.Equal(0, (await GetJsonAsync(me, "/api/notifications")).GetProperty("unreadCount").GetInt32());
        Assert.Equal(1, (await GetJsonAsync(other, "/api/notifications")).GetProperty("unreadCount").GetInt32());
    }

    [Fact]
    public async Task Marking_read_without_ids_is_a_validation_problem()
    {
        var me = await CreateUserAsync(factory, AuthRoles.Coordinator);

        await AssertProblemAsync(
            await me.Client.PostAsJsonAsync("/api/notifications/read", new { ids = Array.Empty<Guid>() }),
            HttpStatusCode.BadRequest, "validation_failed");
    }

    // ---- Devices -----------------------------------------------------------------------------------------------

    [Fact]
    public async Task Registering_the_same_token_twice_keeps_one_row()
    {
        var driver = await CreateUserAsync(factory, AuthRoles.Driver);
        var token = NewToken();

        var first = await RegisterAsync(driver, token);
        var second = await RegisterAsync(driver, token, "ios");

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(await IdAsync(first), await IdAsync(second));
        var row = Assert.Single(await DevicesAsync(token));
        Assert.Equal(DevicePlatform.Ios, row.Platform);
    }

    [Fact]
    public async Task A_token_registered_by_another_user_moves_to_them_and_is_active_again()
    {
        var (driver, mechanic) = (await CreateUserAsync(factory, AuthRoles.Driver), await CreateUserAsync(factory, AuthRoles.Mechanic));
        var token = NewToken();
        await RegisterAsync(driver, token);
        await DeactivateAsync(token);

        Assert.Equal(HttpStatusCode.OK, (await RegisterAsync(mechanic, token)).StatusCode);

        var row = Assert.Single(await DevicesAsync(token));
        Assert.Equal(mechanic.Id, row.UserId);
        Assert.True(row.IsActive);
    }

    [Fact]
    public async Task Removing_someone_elses_device_is_404_and_your_own_is_204()
    {
        var (driver, other) = (await CreateUserAsync(factory, AuthRoles.Driver), await CreateUserAsync(factory, AuthRoles.Driver));
        var token = NewToken();
        var id = await IdAsync(await RegisterAsync(driver, token));

        await AssertProblemAsync(await other.Client.DeleteAsync($"/api/notifications/devices/{id}"),
            HttpStatusCode.NotFound, "notifications.device_not_found");
        Assert.Single(await DevicesAsync(token));

        Assert.Equal(HttpStatusCode.NoContent, (await driver.Client.DeleteAsync($"/api/notifications/devices/{id}")).StatusCode);
        Assert.Empty(await DevicesAsync(token));
    }

    [Theory]
    [InlineData("", "android")]
    [InlineData("ExponentPushToken[x]", "windows")]
    public async Task Invalid_registration_is_400(string token, string platform)
    {
        var driver = await CreateUserAsync(factory, AuthRoles.Driver);

        var response = await RegisterAsync(driver, token, platform);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Blank_token_is_a_validation_problem()
    {
        var driver = await CreateUserAsync(factory, AuthRoles.Driver);

        await AssertProblemAsync(await RegisterAsync(driver, " "), HttpStatusCode.BadRequest, "validation_failed");
    }

    [Theory]
    [InlineData(AuthRoles.Coordinator)]
    [InlineData(AuthRoles.Customer)]
    [InlineData(AuthRoles.Owner)]
    public async Task Web_roles_cant_register_phones_or_use_the_switches(string role)
    {
        var user = await CreateUserAsync(factory, role);

        Assert.Equal(HttpStatusCode.Forbidden, (await RegisterAsync(user, NewToken())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.Client.GetAsync("/api/notifications/preferences")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.Client.PutAsJsonAsync("/api/notifications/preferences",
            new { tripUpdates = false, chatMessages = false })).StatusCode);
    }

    // ---- Preferences -------------------------------------------------------------------------------------------

    [Fact]
    public async Task Preferences_start_on_and_a_change_is_yours_only()
    {
        var (me, other) = (await CreateUserAsync(factory, AuthRoles.Driver), await CreateUserAsync(factory, AuthRoles.Mechanic));
        AssertSwitches(await GetJsonAsync(me, "/api/notifications/preferences"), trip: true, chat: true);

        var put = await me.Client.PutAsJsonAsync("/api/notifications/preferences", new { tripUpdates = false, chatMessages = true });
        AssertSwitches(await ReadJsonAsync(put), trip: false, chat: true);

        // Changing again updates the same row.
        await me.Client.PutAsJsonAsync("/api/notifications/preferences", new { tripUpdates = false, chatMessages = false });
        AssertSwitches(await GetJsonAsync(me, "/api/notifications/preferences"), trip: false, chat: false);
        AssertSwitches(await GetJsonAsync(other, "/api/notifications/preferences"), trip: true, chat: true);
    }

    // ---- Helpers -----------------------------------------------------------------------------------------------

    private static string NewToken() => $"ExponentPushToken[{Guid.NewGuid():N}]";

    private static Task<HttpResponseMessage> RegisterAsync(ChatTestUser user, string token, string platform = "android") =>
        user.Client.PostAsJsonAsync("/api/notifications/devices", new { pushToken = token, platform });

    private static async Task<Guid> IdAsync(HttpResponseMessage response) =>
        (await ReadJsonAsync(response)).GetProperty("id").GetGuid();

    private static string[] Titles(JsonElement page) =>
        page.GetProperty("items").EnumerateArray().Select(n => n.GetProperty("title").GetString()!).ToArray();

    private static void AssertSwitches(JsonElement preferences, bool trip, bool chat)
    {
        Assert.Equal(trip, preferences.GetProperty("tripUpdates").GetBoolean());
        Assert.Equal(chat, preferences.GetProperty("chatMessages").GetBoolean());
    }

    /// <summary>Stores one notification through the public contract and returns its id.</summary>
    private async Task<Guid> NotifyAsync(string title, Guid userId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<INotificationSender>().SendAsync(new NotificationRequest(
            [userId], NotificationType.TripAssigned, title, "Body", new NotificationData(), NotificationChannels.InApp));

        return await scope.ServiceProvider.GetRequiredService<NotificationsDbContext>().Notifications
            .Where(n => n.RecipientUserId == userId && n.Title == title).Select(n => n.Id).SingleAsync();
    }

    private Task<DateTimeOffset?> ReadAtAsync(Guid id) =>
        WithDbAsync(db => db.Notifications.Where(n => n.Id == id).Select(n => n.ReadAt).SingleAsync());

    private Task<List<DevicePushToken>> DevicesAsync(string token) =>
        WithDbAsync(db => db.DevicePushTokens.AsNoTracking().Where(d => d.Token == token).ToListAsync());

    private Task DeactivateAsync(string token) =>
        WithDbAsync(async db =>
        {
            (await db.DevicePushTokens.SingleAsync(d => d.Token == token)).Deactivate();
            return await db.SaveChangesAsync();
        });

    private async Task<T> WithDbAsync<T>(Func<NotificationsDbContext, Task<T>> query)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<NotificationsDbContext>());
    }
}
