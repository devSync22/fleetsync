using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using FleetSync.IntegrationTests.Auth;
using FleetSync.Modules.Auth.Domain;
using FleetSync.Modules.Trips.Contracts;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using static FleetSync.IntegrationTests.Auth.AuthTestHelpers;
using static FleetSync.IntegrationTests.Chat.ChatTestHelpers;

namespace FleetSync.IntegrationTests.Chat;

/// <summary>
/// The chat SignalR hub (chat-module-plan.md §5) with a real SignalR client. It connects like a browser: WebSockets with
/// the token in ?access_token=, which is the path the hub's JWT hook has to handle.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class ChatHubTests(AuthApiFactory factory)
{
    // Events are pushed before the REST call returns but arrive asynchronously; this is how long "nothing arrived" waits.
    private static readonly TimeSpan Quiet = TimeSpan.FromMilliseconds(500);

    [Fact]
    public async Task Connecting_without_a_token_is_refused_with_401()
    {
        var error = await Assert.ThrowsAsync<HttpRequestException>(() => ConnectAsync(token: null));
        Assert.Equal(HttpStatusCode.Unauthorized, error.StatusCode);
    }

    [Fact]
    public async Task Roles_that_cannot_chat_are_refused_with_403()
    {
        var owner = await CreateUserAsync(factory, AuthRoles.Owner);

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => ConnectAsync(owner));
        Assert.Equal(HttpStatusCode.Forbidden, error.StatusCode);
    }

    [Fact]
    public async Task A_new_message_reaches_both_people_in_the_thread_and_nobody_else()
    {
        var o = await CreateOrderAsync(factory);
        await using var driver = await ConnectAsync(o.Driver);
        await using var coordinator = await ConnectAsync(o.Coordinator);
        await using var mechanic = await ConnectAsync(o.Mechanic);
        await using var customer = await ConnectAsync(o.Customer);

        var sent = await ReadJsonAsync(await SendAsync(o.Coordinator, o.Number, o.Driver.Id, "Load at gate 3"));

        var received = await driver.NextAsync("MessageReceived");
        Assert.Equal(o.Number, received.GetProperty("orderNumber").GetString());
        Assert.Equal(o.Coordinator.Id, received.GetProperty("participantId").GetGuid());
        var message = received.GetProperty("message");
        Assert.Equal(sent.GetProperty("id").GetGuid(), message.GetProperty("id").GetGuid());
        Assert.Equal("Load at gate 3", message.GetProperty("text").GetString());
        Assert.Equal("sent", message.GetProperty("status").GetString()); // kebab-case enums, like REST

        // The sender's devices get it too, with the participant seen from their side.
        Assert.Equal(o.Driver.Id, (await coordinator.NextAsync("MessageReceived")).GetProperty("participantId").GetGuid());

        // Same order, not in this thread.
        await Task.Delay(Quiet);
        Assert.Empty(mechanic.Events);
        Assert.Empty(customer.Events);
    }

    [Fact]
    public async Task A_retried_send_is_not_pushed_again()
    {
        var o = await CreateOrderAsync(factory);
        await using var driver = await ConnectAsync(o.Driver);
        var clientMessageId = Guid.NewGuid();

        Assert.Equal(HttpStatusCode.Created, (await SendAsync(o.Coordinator, o.Number, o.Driver.Id, clientMessageId: clientMessageId)).StatusCode);
        await driver.NextAsync("MessageReceived");
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(o.Coordinator, o.Number, o.Driver.Id, clientMessageId: clientMessageId)).StatusCode);

        await Task.Delay(Quiet);
        Assert.Empty(driver.Events);
    }

    [Fact]
    public async Task MessagesSeen_reaches_the_author_but_not_the_readers_other_threads()
    {
        var o = await CreateOrderAsync(factory);
        var fromDriver = await ReadJsonAsync(await SendAsync(o.Driver, o.Number, o.Coordinator.Id, "Arrived"));
        await SendAsync(o.Mechanic, o.Number, o.Coordinator.Id, "Brakes checked"); // the coordinator's other, unread thread

        await using var driver = await ConnectAsync(o.Driver);
        await using var mechanic = await ConnectAsync(o.Mechanic);
        await using var coordinator = await ConnectAsync(o.Coordinator);

        Assert.Equal(HttpStatusCode.NoContent,
            (await o.Coordinator.Client.PostAsync($"/api/chat/rooms/{o.Number}/threads/{o.Driver.Id}/seen", null)).StatusCode);

        var seen = await driver.NextAsync("MessagesSeen");
        Assert.Equal(o.Coordinator.Id, seen.GetProperty("readerId").GetGuid());
        Assert.Equal(fromDriver.GetProperty("threadId").GetGuid(), seen.GetProperty("threadId").GetGuid());
        Assert.Equal([fromDriver.GetProperty("id").GetGuid()], seen.GetProperty("messageIds").EnumerateArray().Select(id => id.GetGuid()));

        await Task.Delay(Quiet);
        Assert.Empty(mechanic.Events);
        Assert.Empty(coordinator.Events);
    }

    [Fact]
    public async Task RoomUpdated_reaches_everyone_in_the_room_when_its_status_changes()
    {
        var o = await CreateOrderAsync(factory);
        var other = await CreateOrderAsync(factory);
        var listeners = new[]
        {
            await ConnectAsync(o.Coordinator), await ConnectAsync(o.Customer), await ConnectAsync(o.Driver), await ConnectAsync(o.Mechanic),
        };
        await using var outsider = await ConnectAsync(other.Driver);

        await CompleteTripAsync(factory, o);

        foreach (var listener in listeners)
        {
            var updated = await listener.NextAsync("RoomUpdated");
            Assert.Equal(o.Number, updated.GetProperty("orderNumber").GetString());
            Assert.Equal("completed", updated.GetProperty("orderStatus").GetString());
            Assert.Equal("completed", updated.GetProperty("tripStatus").GetString());
            Assert.True(updated.GetProperty("isReadOnly").GetBoolean());
            await listener.DisposeAsync();
        }

        await Task.Delay(Quiet);
        Assert.Empty(outsider.Events);
    }

    [Fact]
    public async Task A_reassignment_sends_RoomUpdated_to_the_new_and_the_removed_driver()
    {
        var o = await CreateOrderAsync(factory, started: false);
        var newDriver = await CreateUserAsync(factory, AuthRoles.Driver);
        await using var removed = await ConnectAsync(o.Driver);
        await using var added = await ConnectAsync(newDriver);

        await ReassignDriverAsync(factory, o, newDriver.Id);

        foreach (var listener in new[] { removed, added })
        {
            var updated = await listener.NextAsync("RoomUpdated");
            Assert.Equal(o.Number, updated.GetProperty("orderNumber").GetString());
            Assert.False(updated.GetProperty("isReadOnly").GetBoolean());
        }
    }

    [Fact]
    public async Task Pickup_and_delivery_change_no_room_and_send_no_RoomUpdated()
    {
        var o = await CreateOrderAsync(factory);
        await using var driver = await ConnectAsync(o.Driver);

        await PublishAsync(factory, new CargoPickedUp(o.TripId, o.TripNumber, o.OrderId, o.Number, o.Driver.Id, o.Mechanic.Id, DateTimeOffset.UtcNow));
        await PublishAsync(factory, new TripDelivered(o.TripId, o.TripNumber, o.OrderId, o.Number, o.Driver.Id, o.Mechanic.Id, DateTimeOffset.UtcNow));

        await Task.Delay(Quiet);
        Assert.Empty(driver.Events);
    }

    [Fact]
    public async Task Order_status_changes_send_RoomUpdated_to_the_people_now_in_the_room()
    {
        var customer = await CreateUserAsync(factory, AuthRoles.Customer);
        var coordinator = await CreateUserAsync(factory, AuthRoles.Coordinator);
        await using var forCustomer = await ConnectAsync(customer);
        await using var forCoordinator = await ConnectAsync(coordinator);

        var order = await PlaceOrderAsync(factory, customer.Id);

        var placed = await forCustomer.NextAsync("RoomUpdated");
        Assert.Equal(order.OrderNumber, placed.GetProperty("orderNumber").GetString());
        Assert.Equal("pending-review", placed.GetProperty("orderStatus").GetString());
        Assert.Empty(forCoordinator.Events);

        await QuoteOrderAsync(factory, order.Id, coordinator.Id);

        foreach (var listener in new[] { forCustomer, forCoordinator })
        {
            var quoted = await listener.NextAsync("RoomUpdated");
            Assert.Equal("quoted", quoted.GetProperty("orderStatus").GetString());
            Assert.False(quoted.GetProperty("isReadOnly").GetBoolean());
        }
    }

    private Task<HubListener> ConnectAsync(ChatTestUser user) =>
        ConnectAsync(user.Client.DefaultRequestHeaders.Authorization!.Parameter);

    private async Task<HubListener> ConnectAsync(string? token)
    {
        var server = factory.Server;
        var query = token is null ? "" : $"?access_token={Uri.EscapeDataString(token)}";
        var connection = new HubConnectionBuilder()
            .WithUrl(new Uri(server.BaseAddress, "/api/chat/hub" + query), options =>
            {
                options.Transports = HttpTransportType.WebSockets;
                options.HttpMessageHandlerFactory = _ => server.CreateHandler();
                options.WebSocketFactory = (context, cancellationToken) =>
                    new ValueTask<System.Net.WebSockets.WebSocket>(server.CreateWebSocketClient().ConnectAsync(context.Uri, cancellationToken));
            })
            .Build();

        var listener = new HubListener(connection);
        await connection.StartAsync();
        return listener;
    }

    /// <summary>Records every hub event a connection receives.</summary>
    private sealed class HubListener : IAsyncDisposable
    {
        private readonly HubConnection _connection;

        public HubListener(HubConnection connection)
        {
            _connection = connection;
            foreach (var name in new[] { "MessageReceived", "MessagesSeen", "RoomUpdated" })
            {
                connection.On<JsonElement>(name, payload => Events.Enqueue((name, payload)));
            }
        }

        public ConcurrentQueue<(string Name, JsonElement Payload)> Events { get; } = new();

        /// <summary>Takes the next event, which must be <paramref name="name"/>; fails after 5 seconds.</summary>
        public async Task<JsonElement> NextAsync(string name)
        {
            var deadline = DateTime.UtcNow.AddSeconds(5);
            (string Name, JsonElement Payload) next;
            while (!Events.TryDequeue(out next))
            {
                Assert.True(DateTime.UtcNow < deadline, $"No {name} event arrived.");
                await Task.Delay(20);
            }

            Assert.Equal(name, next.Name);
            return next.Payload;
        }

        public ValueTask DisposeAsync() => _connection.DisposeAsync();
    }
}
