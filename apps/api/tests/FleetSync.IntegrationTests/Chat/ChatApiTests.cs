using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FleetSync.IntegrationTests.Auth;
using FleetSync.Modules.Auth.Domain;
using FleetSync.Modules.Chat.Application;
using FleetSync.Modules.Chat.Application.Messages;
using FleetSync.Modules.Chat.Application.Participants;
using FleetSync.Modules.Chat.Application.Realtime;
using FleetSync.Modules.Chat.Infrastructure.Persistence;
using FleetSync.Modules.Notifications.Contracts;
using FleetSync.Modules.Notifications.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using static FleetSync.IntegrationTests.Auth.AuthTestHelpers;
using static FleetSync.IntegrationTests.Chat.ChatTestHelpers;

namespace FleetSync.IntegrationTests.Chat;

/// <summary>The chat REST API end to end (chat-module-plan.md §2–§6) with real users, orders and trips.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class ChatApiTests(AuthApiFactory factory)
{
    [Fact]
    public async Task Signed_out_gets_401()
    {
        var response = await factory.CreateClient().GetAsync("/api/chat/rooms");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Owner_and_fleet_administrator_get_403()
    {
        var owner = await CreateUserAsync(factory, AuthRoles.Owner);
        var admin = await CreateAdminClientAsync(factory);

        Assert.Equal(HttpStatusCode.Forbidden, (await owner.Client.GetAsync("/api/chat/rooms")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync("/api/chat/rooms")).StatusCode);
    }

    [Fact]
    public async Task Allowed_pairs_can_send_and_every_other_pair_gets_403()
    {
        var o = await CreateOrderAsync(factory);
        (ChatTestUser From, ChatTestUser To)[] allowed =
        [
            (o.Coordinator, o.Customer), (o.Coordinator, o.Driver), (o.Coordinator, o.Mechanic),
            (o.Customer, o.Coordinator), (o.Driver, o.Coordinator), (o.Driver, o.Mechanic),
            (o.Mechanic, o.Coordinator), (o.Mechanic, o.Driver),
        ];
        (ChatTestUser From, ChatTestUser To)[] blocked =
        [
            (o.Customer, o.Driver), (o.Customer, o.Mechanic), (o.Driver, o.Customer), (o.Mechanic, o.Customer),
            (o.Driver, o.Driver),
        ];

        foreach (var (from, to) in allowed)
        {
            Assert.Equal(HttpStatusCode.Created, (await SendAsync(from, o.Number, to.Id)).StatusCode);
        }

        foreach (var (from, to) in blocked)
        {
            await AssertProblemAsync(await SendAsync(from, o.Number, to.Id), HttpStatusCode.Forbidden, "chat.participant_not_allowed");
        }

        // Someone who isn't on the order at all.
        await AssertProblemAsync(await SendAsync(o.Coordinator, o.Number, Guid.NewGuid()), HttpStatusCode.Forbidden, "chat.participant_not_allowed");
    }

    [Fact]
    public async Task Customer_sees_only_the_coordinator_and_only_a_coordinator_gets_phone_numbers()
    {
        var o = await CreateOrderAsync(factory);

        var forCustomer = (await GetJsonAsync(o.Customer, $"/api/chat/rooms/{o.Number}/participants")).EnumerateArray().ToList();
        var coordinator = Assert.Single(forCustomer);
        Assert.Equal(o.Coordinator.Id, coordinator.GetProperty("userId").GetGuid());
        Assert.Equal("coordinator", coordinator.GetProperty("role").GetString());

        var forCoordinator = (await GetJsonAsync(o.Coordinator, $"/api/chat/rooms/{o.Number}/participants")).EnumerateArray()
            .ToDictionary(p => p.GetProperty("role").GetString()!, p => p.GetProperty("phone"));
        Assert.Equal(["customer", "driver", "mechanic"], forCoordinator.Keys.Order());
        Assert.Equal("077 111 1111", forCoordinator["customer"].GetString());
        Assert.Equal("077 222 2222", forCoordinator["driver"].GetString());
        Assert.Null(forCoordinator["mechanic"].GetString());

        var forDriver = (await GetJsonAsync(o.Driver, $"/api/chat/rooms/{o.Number}/participants")).EnumerateArray()
            .Select(p => p.GetProperty("role").GetString()).Order();
        Assert.Equal(["coordinator", "mechanic"], forDriver);
    }

    [Fact]
    public async Task A_room_the_user_is_not_on_is_404_never_403()
    {
        var o = await CreateOrderAsync(factory);
        var outsider = await CreateUserAsync(factory, AuthRoles.Coordinator);
        var thread = $"/api/chat/rooms/{o.Number}/threads/{o.Driver.Id}";

        foreach (var url in new[] { $"/api/chat/rooms/{o.Number}", $"/api/chat/rooms/{o.Number}/participants", thread + "/messages", "/api/chat/rooms/ORD-NOPE" })
        {
            await AssertProblemAsync(await outsider.Client.GetAsync(url), HttpStatusCode.NotFound, "chat.room_not_found");
        }

        await AssertProblemAsync(await SendAsync(outsider, o.Number, o.Driver.Id), HttpStatusCode.NotFound, "chat.room_not_found");
        await AssertProblemAsync(await outsider.Client.PostAsync(thread + "/seen", null), HttpStatusCode.NotFound, "chat.room_not_found");
        Assert.Equal(0, (await GetJsonAsync(outsider, "/api/chat/rooms")).GetProperty("totalCount").GetInt32());
    }

    [Fact]
    public async Task Sending_the_same_clientMessageId_again_returns_the_stored_message()
    {
        var o = await CreateOrderAsync(factory);
        var clientMessageId = Guid.NewGuid();

        var first = await SendAsync(o.Driver, o.Number, o.Coordinator.Id, "Reached the warehouse", clientMessageId);
        var retry = await SendAsync(o.Driver, o.Number, o.Coordinator.Id, "Reached the warehouse", clientMessageId);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        var stored = await ReadJsonAsync(first);
        var again = await ReadJsonAsync(retry);
        Assert.Equal(stored.GetProperty("id").GetGuid(), again.GetProperty("id").GetGuid());
        Assert.Equal(stored.GetProperty("sentAt").GetDateTimeOffset(), again.GetProperty("sentAt").GetDateTimeOffset());
        Assert.Equal(clientMessageId, stored.GetProperty("clientMessageId").GetGuid());

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ChatDbContext>();
        Assert.Equal(1, await db.Messages.CountAsync(m => m.ClientMessageId == clientMessageId));
    }

    [Fact]
    public async Task Text_and_clientMessageId_are_validated()
    {
        var o = await CreateOrderAsync(factory);

        await AssertProblemAsync(await SendAsync(o.Driver, o.Number, o.Coordinator.Id, "   "), HttpStatusCode.BadRequest, "validation_failed");
        await AssertProblemAsync(await SendAsync(o.Driver, o.Number, o.Coordinator.Id, new string('a', 1001)), HttpStatusCode.BadRequest, "validation_failed");
        await AssertProblemAsync(await SendAsync(o.Driver, o.Number, o.Coordinator.Id, clientMessageId: Guid.Empty), HttpStatusCode.BadRequest, "validation_failed");

        var trimmed = await ReadJsonAsync(await SendAsync(o.Driver, o.Number, o.Coordinator.Id, "  On my way  "));
        Assert.Equal("On my way", trimmed.GetProperty("text").GetString());
    }

    [Fact]
    public async Task Messages_come_oldest_first_and_older_pages_load_with_before()
    {
        var o = await CreateOrderAsync(factory);
        for (var i = 1; i <= 25; i++)
        {
            (await SendAsync(o.Coordinator, o.Number, o.Driver.Id, $"m{i}")).EnsureSuccessStatusCode();
        }

        var thread = $"/api/chat/rooms/{o.Number}/threads/{o.Coordinator.Id}/messages";
        var latest = await GetJsonAsync(o.Driver, thread + "?pageSize=20");
        var latestTexts = latest.GetProperty("items").EnumerateArray().Select(m => m.GetProperty("text").GetString()).ToList();
        Assert.Equal(Enumerable.Range(6, 20).Select(i => $"m{i}"), latestTexts);
        Assert.True(latest.GetProperty("hasMore").GetBoolean());

        var oldestId = latest.GetProperty("items")[0].GetProperty("id").GetGuid();
        var older = await GetJsonAsync(o.Driver, $"{thread}?pageSize=20&before={oldestId}");
        Assert.Equal(Enumerable.Range(1, 5).Select(i => $"m{i}"), older.GetProperty("items").EnumerateArray().Select(m => m.GetProperty("text").GetString()));
        Assert.False(older.GetProperty("hasMore").GetBoolean());

        // A message id from another thread is rejected.
        await AssertProblemAsync(await o.Driver.Client.GetAsync($"{thread}?before={Guid.NewGuid()}"), HttpStatusCode.BadRequest, "validation_failed");
    }

    [Fact]
    public async Task Unread_counts_drop_when_the_recipient_marks_the_thread_seen()
    {
        var o = await CreateOrderAsync(factory);
        (await SendAsync(o.Driver, o.Number, o.Coordinator.Id, "Tyre is flat")).EnsureSuccessStatusCode();
        (await SendAsync(o.Driver, o.Number, o.Coordinator.Id, "Waiting at Kadawatha")).EnsureSuccessStatusCode();
        (await SendAsync(o.Coordinator, o.Number, o.Customer.Id, "Small delay")).EnsureSuccessStatusCode();

        var room = await GetJsonAsync(o.Coordinator, $"/api/chat/rooms/{o.Number}");
        Assert.Equal(2, room.GetProperty("unreadCount").GetInt32());
        Assert.Equal(2, room.GetProperty("threadUnread").GetProperty(o.Driver.Id.ToString()).GetInt32());
        Assert.Equal(0, room.GetProperty("threadUnread").GetProperty(o.Customer.Id.ToString()).GetInt32());
        Assert.Equal("Small delay", room.GetProperty("lastMessage").GetProperty("text").GetString());

        var seen = await o.Coordinator.Client.PostAsync($"/api/chat/rooms/{o.Number}/threads/{o.Driver.Id}/seen", null);
        Assert.Equal(HttpStatusCode.NoContent, seen.StatusCode);

        Assert.Equal(0, (await GetJsonAsync(o.Coordinator, $"/api/chat/rooms/{o.Number}")).GetProperty("unreadCount").GetInt32());
        var driverView = await GetJsonAsync(o.Driver, $"/api/chat/rooms/{o.Number}/threads/{o.Coordinator.Id}/messages");
        Assert.All(driverView.GetProperty("items").EnumerateArray(), m => Assert.Equal("seen", m.GetProperty("status").GetString()));
    }

    [Fact]
    public async Task A_completed_order_is_read_only_but_its_history_stays_readable()
    {
        var o = await CreateOrderAsync(factory);
        var clientMessageId = Guid.NewGuid();
        (await SendAsync(o.Driver, o.Number, o.Coordinator.Id, "Delivered", clientMessageId)).EnsureSuccessStatusCode();

        await CompleteTripAsync(factory, o);

        await AssertProblemAsync(await SendAsync(o.Driver, o.Number, o.Coordinator.Id), HttpStatusCode.Conflict, "chat.room_closed");
        // A late retry of a message stored before the order closed still gets its message back.
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(o.Driver, o.Number, o.Coordinator.Id, "Delivered", clientMessageId)).StatusCode);

        Assert.True((await GetJsonAsync(o.Coordinator, $"/api/chat/rooms/{o.Number}")).GetProperty("isReadOnly").GetBoolean());
        var history = await GetJsonAsync(o.Coordinator, $"/api/chat/rooms/{o.Number}/threads/{o.Driver.Id}/messages");
        Assert.Single(history.GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task A_cancelled_order_is_read_only_but_its_history_stays_readable()
    {
        var o = await CreateOrderAsync(factory, started: false);
        (await SendAsync(o.Customer, o.Number, o.Coordinator.Id, "Can you come earlier?")).EnsureSuccessStatusCode();

        await CancelTripAsync(factory, o);

        await AssertProblemAsync(await SendAsync(o.Coordinator, o.Number, o.Customer.Id), HttpStatusCode.Conflict, "chat.room_closed");
        var room = await GetJsonAsync(o.Customer, $"/api/chat/rooms/{o.Number}");
        Assert.True(room.GetProperty("isReadOnly").GetBoolean());
        Assert.Equal("cancelled", room.GetProperty("tripStatus").GetString());
        var history = await GetJsonAsync(o.Customer, $"/api/chat/rooms/{o.Number}/threads/{o.Coordinator.Id}/messages");
        Assert.Single(history.GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task A_trip_assigned_before_chat_listened_has_its_coordinator()
    {
        // CreateOrderAsync saves the trip without publishing any trip event: the coordinator comes from ITripsForChat.
        var o = await CreateOrderAsync(factory);

        var forCustomer = (await GetJsonAsync(o.Customer, $"/api/chat/rooms/{o.Number}/participants")).EnumerateArray();
        Assert.Equal(o.Coordinator.Id, Assert.Single(forCustomer).GetProperty("userId").GetGuid());
        Assert.Equal(HttpStatusCode.Created, (await SendAsync(o.Customer, o.Number, o.Coordinator.Id)).StatusCode);
        Assert.Equal(o.Number, Assert.Single((await GetJsonAsync(o.Coordinator, "/api/chat/rooms")).GetProperty("items").EnumerateArray())
            .GetProperty("orderNumber").GetString());
    }

    [Fact]
    public async Task A_new_order_has_a_room_for_its_customer_and_the_quoting_coordinator_joins_it()
    {
        var customer = await CreateUserAsync(factory, AuthRoles.Customer);
        var coordinator = await CreateUserAsync(factory, AuthRoles.Coordinator);
        var order = await PlaceOrderAsync(factory, customer.Id);

        var room = Assert.Single((await GetJsonAsync(customer, "/api/chat/rooms")).GetProperty("items").EnumerateArray());
        Assert.Equal(order.OrderNumber, room.GetProperty("orderNumber").GetString());
        Assert.Equal("Nugegoda → Kurunegala", room.GetProperty("route").GetString());
        Assert.Equal("pending-review", room.GetProperty("orderStatus").GetString());
        Assert.Equal(JsonValueKind.Null, room.GetProperty("tripNumber").ValueKind);
        Assert.Empty(room.GetProperty("participants").EnumerateArray());
        // Before the review nobody can answer.
        await AssertProblemAsync(await SendAsync(customer, order.OrderNumber, coordinator.Id), HttpStatusCode.Conflict, "chat.no_coordinator");

        await QuoteOrderAsync(factory, order.Id, coordinator.Id);

        Assert.Equal(HttpStatusCode.Created, (await SendAsync(customer, order.OrderNumber, coordinator.Id, "Is Saturday fine?")).StatusCode);
        var forCoordinator = await GetJsonAsync(coordinator, $"/api/chat/rooms/{order.OrderNumber}");
        Assert.Equal("quoted", forCoordinator.GetProperty("orderStatus").GetString());
        Assert.Equal(customer.Id, Assert.Single(forCoordinator.GetProperty("participants").EnumerateArray()).GetProperty("userId").GetGuid());
    }

    [Fact]
    public async Task Sending_creates_a_chat_message_notification_for_the_recipient_only()
    {
        var o = await CreateOrderAsync(factory);
        var message = await ReadJsonAsync(await SendAsync(o.Mechanic, o.Number, o.Driver.Id, "Bring the spare wheel"));

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
        var notification = Assert.Single(await db.Notifications
            .Where(n => n.RecipientUserId == o.Driver.Id || n.RecipientUserId == o.Mechanic.Id).ToListAsync());

        Assert.Equal(o.Driver.Id, notification.RecipientUserId);
        Assert.Equal(NotificationType.ChatMessage, notification.Type);
        Assert.Equal($"New message from {o.Mechanic.Name}", notification.Title);
        Assert.Equal("Bring the spare wheel", notification.Body);
        Assert.Equal(o.Number, notification.Data.OrderNumber);
        Assert.Equal(message.GetProperty("threadId").GetGuid(), notification.Data.ThreadId);
        Assert.Equal(o.Mechanic.Id, notification.Data.ParticipantId);
    }

    [Fact]
    public async Task Rooms_list_searches_and_shows_only_the_users_orders()
    {
        var first = await CreateOrderAsync(factory);
        var second = await CreateOrderAsync(factory);

        var all = await GetJsonAsync(first.Driver, "/api/chat/rooms");
        Assert.Equal(first.Number, Assert.Single(all.GetProperty("items").EnumerateArray()).GetProperty("orderNumber").GetString());

        var found = await GetJsonAsync(second.Customer, $"/api/chat/rooms?search={second.Number.ToLowerInvariant()}");
        Assert.Equal(1, found.GetProperty("totalCount").GetInt32());
        Assert.Equal(0, (await GetJsonAsync(second.Customer, "/api/chat/rooms?search=no-such-order")).GetProperty("totalCount").GetInt32());
    }

    [Fact]
    public async Task A_real_order_with_an_assigned_trip_gets_a_room_with_its_people()
    {
        var o = await CreateOrderAsync(factory);

        var room = await GetJsonAsync(o.Coordinator, $"/api/chat/rooms/{o.Number}");
        Assert.Equal(o.TripNumber, room.GetProperty("tripNumber").GetString());
        Assert.Equal(o.CompanyName, room.GetProperty("customerName").GetString());
        Assert.Equal("in-progress", room.GetProperty("orderStatus").GetString());
        Assert.Equal("in-progress", room.GetProperty("tripStatus").GetString());
        Assert.Equal("Nugegoda → Kurunegala", room.GetProperty("route").GetString());
        Assert.False(room.GetProperty("isReadOnly").GetBoolean());

        var people = (await GetJsonAsync(o.Coordinator, $"/api/chat/rooms/{o.Number}/participants")).EnumerateArray()
            .ToDictionary(p => p.GetProperty("userId").GetGuid());
        Assert.Equal([o.Customer.Id, o.Driver.Id, o.Mechanic.Id], people.Keys.Order());
        Assert.Equal(o.Customer.Name, people[o.Customer.Id].GetProperty("name").GetString());
        Assert.Equal($"Customer · {o.CompanyName}", people[o.Customer.Id].GetProperty("detail").GetString());
        Assert.Equal(o.Driver.Name, people[o.Driver.Id].GetProperty("name").GetString());
        // Not "Driver · <plate>" yet: ITripsForChat has no vehicle (DI-45).
        Assert.Equal("Driver", people[o.Driver.Id].GetProperty("detail").GetString());
    }

    [Fact]
    public async Task A_driver_sees_only_rooms_of_trips_they_are_assigned_to_and_loses_the_room_when_reassigned()
    {
        var o = await CreateOrderAsync(factory, started: false);
        var other = await CreateOrderAsync(factory);
        var newDriver = await CreateUserAsync(factory, AuthRoles.Driver);

        var rooms = await GetJsonAsync(o.Driver, "/api/chat/rooms");
        Assert.Equal(o.Number, Assert.Single(rooms.GetProperty("items").EnumerateArray()).GetProperty("orderNumber").GetString());
        await AssertProblemAsync(await o.Driver.Client.GetAsync($"/api/chat/rooms/{other.Number}"), HttpStatusCode.NotFound, "chat.room_not_found");

        await ReassignDriverAsync(factory, o, newDriver.Id);

        Assert.Equal(0, (await GetJsonAsync(o.Driver, "/api/chat/rooms")).GetProperty("totalCount").GetInt32());
        await AssertProblemAsync(await o.Driver.Client.GetAsync($"/api/chat/rooms/{o.Number}"), HttpStatusCode.NotFound, "chat.room_not_found");
        var forNewDriver = (await GetJsonAsync(newDriver, $"/api/chat/rooms/{o.Number}/participants")).EnumerateArray()
            .Select(p => p.GetProperty("userId").GetGuid()).Order();
        Assert.Equal(new[] { o.Coordinator.Id, o.Mechanic.Id }.Order(), forNewDriver);
    }

    [Fact]
    public async Task A_resend_with_the_same_clientMessageId_creates_no_second_notification()
    {
        var o = await CreateOrderAsync(factory);
        var clientMessageId = Guid.NewGuid();

        Assert.Equal(HttpStatusCode.Created, (await SendAsync(o.Driver, o.Number, o.Coordinator.Id, "On my way", clientMessageId)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(o.Driver, o.Number, o.Coordinator.Id, "On my way", clientMessageId)).StatusCode);

        Assert.Single(await NotificationsForAsync(o.Coordinator.Id));
    }

    [Fact]
    public async Task A_long_message_is_cut_to_a_100_character_preview_in_the_notification()
    {
        var o = await CreateOrderAsync(factory);
        var text = new string('a', 60) + " " + new string('b', 200);

        await SendAsync(o.Coordinator, o.Number, o.Driver.Id, text);

        var body = Assert.Single(await NotificationsForAsync(o.Driver.Id)).Body;
        Assert.Equal(ChatService.NotificationBodyLength, body.Length);
        Assert.Equal(text[..99] + "…", body);
    }

    [Fact]
    public async Task A_recipient_with_chat_messages_switched_off_gets_no_notification()
    {
        var o = await CreateOrderAsync(factory);
        var off = await o.Mechanic.Client.PutAsJsonAsync("/api/notifications/preferences", new { tripUpdates = true, chatMessages = false });
        Assert.True(off.IsSuccessStatusCode);

        Assert.Equal(HttpStatusCode.Created, (await SendAsync(o.Driver, o.Number, o.Mechanic.Id, "Brakes?")).StatusCode);

        Assert.Empty(await NotificationsForAsync(o.Mechanic.Id));
    }

    [Fact]
    public async Task A_failing_notification_never_fails_the_send()
    {
        var o = await CreateOrderAsync(factory);
        await using var scope = factory.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var chat = new ChatService(
            services.GetRequiredService<ChatDbContext>(),
            services.GetRequiredService<IChatParticipantResolver>(),
            new ThrowingNotificationSender(),
            services.GetRequiredService<ChatEvents>(),
            TimeProvider.System,
            NullLogger<ChatService>.Instance);

        var result = await chat.SendAsync(o.Driver.Id, o.Number, o.Coordinator.Id,
            new SendChatMessageRequest(Guid.NewGuid(), "Still saved"), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.True(result.Value.Created);
        Assert.Equal("Still saved", result.Value.Message.Text);
    }

    [Fact]
    public async Task The_room_list_includes_the_people_each_user_may_message()
    {
        var o = await CreateOrderAsync(factory);

        var customerRoom = (await GetJsonAsync(o.Customer, "/api/chat/rooms")).GetProperty("items")[0];
        var onlyCoordinator = Assert.Single(customerRoom.GetProperty("participants").EnumerateArray());
        Assert.Equal(o.Coordinator.Id, onlyCoordinator.GetProperty("userId").GetGuid());
        Assert.Equal(o.Coordinator.Name, onlyCoordinator.GetProperty("name").GetString());
        Assert.Equal("coordinator", onlyCoordinator.GetProperty("role").GetString());
        Assert.False(onlyCoordinator.TryGetProperty("phone", out _)); // phones stay on GET .../participants

        var driverRoom = (await GetJsonAsync(o.Driver, "/api/chat/rooms")).GetProperty("items")[0];
        Assert.Equal(
            new[] { o.Coordinator.Id, o.Mechanic.Id }.Order(),
            driverRoom.GetProperty("participants").EnumerateArray().Select(p => p.GetProperty("userId").GetGuid()).Order());

        // GET /rooms/{orderNumber} (opened from a notification) carries them too.
        var single = await GetJsonAsync(o.Driver, $"/api/chat/rooms/{o.Number}");
        Assert.Equal(2, single.GetProperty("participants").GetArrayLength());
    }

    private async Task<List<Modules.Notifications.Domain.Notification>> NotificationsForAsync(Guid userId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<NotificationsDbContext>().Notifications
            .Where(n => n.RecipientUserId == userId).ToListAsync();
    }

    private sealed class ThrowingNotificationSender : INotificationSender
    {
        public Task SendAsync(NotificationRequest request, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Notifications are down.");
    }
}
