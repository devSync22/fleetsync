using System.Net;
using System.Text;
using System.Text.Json;
using FleetSync.Modules.Notifications.Contracts;
using FleetSync.Modules.Notifications.Infrastructure.Push;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace FleetSync.Modules.Notifications.UnitTests;

/// <summary>The Expo client with a fake HttpMessageHandler: the real HttpClient, JSON and batching run; only the network is fake.</summary>
public sealed class ExpoPushClientTests
{
    [Fact]
    public async Task Sends_at_most_100_messages_per_request()
    {
        var handler = new FakeExpoHandler();

        await Client(handler).SendAsync(Messages(250), CancellationToken.None);

        Assert.Equal([100, 100, 50], handler.Requests.Select(r => r.Body.GetArrayLength()));
        Assert.All(handler.Requests, r => Assert.Equal(ExpoPushClient.SendUri, r.Uri));
        Assert.All(handler.Requests, r => Assert.Equal(HttpMethod.Post, r.Method));
    }

    [Fact]
    public async Task Returns_only_the_tokens_Expo_reports_as_DeviceNotRegistered()
    {
        var handler = new FakeExpoHandler(_ => Tickets(
            """{ "status": "ok", "id": "1" }""",
            """{ "status": "error", "message": "\"token-1\" is not a registered push notification recipient", "details": { "error": "DeviceNotRegistered" } }""",
            """{ "status": "error", "message": "too big", "details": { "error": "MessageTooBig" } }"""));

        var result = await Client(handler).SendAsync(Messages(3), CancellationToken.None);

        Assert.Equal(["token-1"], result.NotRegistered);
        // Only accepted pushes get a ticket to check later.
        Assert.Equal([new PushTicket("1", "token-0")], result.Tickets);
    }

    [Fact]
    public async Task Tickets_map_back_to_their_own_batch()
    {
        // Second request's first message is token-100; its ticket is DeviceNotRegistered.
        var handler = new FakeExpoHandler(n => n == 2
            ? Tickets("""{ "status": "error", "details": { "error": "DeviceNotRegistered" } }""")
            : Tickets());

        var notRegistered = (await Client(handler).SendAsync(Messages(150), CancellationToken.None)).NotRegistered;

        Assert.Equal(["token-100"], notRegistered);
    }

    [Fact]
    public async Task A_failed_request_is_logged_and_the_next_batch_still_goes()
    {
        var handler = new FakeExpoHandler(n => n == 1
            ? new HttpResponseMessage(HttpStatusCode.InternalServerError)
            : Tickets("""{ "status": "error", "details": { "error": "DeviceNotRegistered" } }"""));

        var notRegistered = (await Client(handler).SendAsync(Messages(101), CancellationToken.None)).NotRegistered;

        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal(["token-100"], notRegistered);
    }

    [Fact]
    public async Task Network_errors_and_bad_json_never_throw()
    {
        var throwing = new FakeExpoHandler(_ => throw new HttpRequestException("network down"));
        var garbage = new FakeExpoHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html>") });

        Assert.Empty((await Client(throwing).SendAsync(Messages(1), CancellationToken.None)).NotRegistered);
        Assert.Empty((await Client(garbage).SendAsync(Messages(1), CancellationToken.None)).NotRegistered);
        Assert.Empty(await Client(throwing).GetNotRegisteredReceiptsAsync(["t1"], CancellationToken.None));
        Assert.Empty(await Client(garbage).GetNotRegisteredReceiptsAsync(["t1"], CancellationToken.None));
    }

    [Fact]
    public async Task Sends_the_access_token_only_when_configured()
    {
        var withToken = new FakeExpoHandler();
        var without = new FakeExpoHandler();

        await Client(withToken, accessToken: "secret").SendAsync(Messages(1), CancellationToken.None);
        await Client(without).SendAsync(Messages(1), CancellationToken.None);

        Assert.Equal("Bearer secret", Assert.Single(withToken.Requests).Authorization);
        Assert.Null(Assert.Single(without.Requests).Authorization);
    }

    [Fact]
    public async Task Disabled_makes_no_http_calls()
    {
        var handler = new FakeExpoHandler();

        Assert.Empty((await Client(handler, enabled: false).SendAsync(Messages(5), CancellationToken.None)).Tickets);
        Assert.Empty(await Client(handler, enabled: false).GetNotRegisteredReceiptsAsync(["t1"], CancellationToken.None));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Message_json_has_what_the_app_reads()
    {
        var handler = new FakeExpoHandler();
        var notificationId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var message = ExpoPushMessage.For(
            new PushMessage(notificationId, userId, NotificationType.ChatMessage, "New message", "Hi", new NotificationData(ThreadId: Guid.Empty)),
            "token-x");

        await Client(handler).SendAsync([message], CancellationToken.None);

        var sent = handler.Requests[0].Body[0];
        Assert.Equal("token-x", sent.GetProperty("to").GetString());
        Assert.Equal("New message", sent.GetProperty("title").GetString());
        Assert.Equal("default", sent.GetProperty("sound").GetString());
        var data = sent.GetProperty("data");
        Assert.Equal("chat-message", data.GetProperty("type").GetString());
        Assert.Equal(notificationId, data.GetProperty("notificationId").GetGuid());
        Assert.Equal(userId, data.GetProperty("userId").GetGuid());
        Assert.Equal(Guid.Empty, data.GetProperty("threadId").GetGuid());
        Assert.False(data.TryGetProperty("tripId", out _));
    }

    [Fact]
    public async Task Receipts_return_only_the_DeviceNotRegistered_ticket_ids_and_ask_for_at_most_1000_ids()
    {
        var handler = new FakeExpoHandler(_ => Json("""
            { "data": {
                "ok-1": { "status": "ok" },
                "gone-1": { "status": "error", "message": "not registered", "details": { "error": "DeviceNotRegistered" } },
                "big-1": { "status": "error", "details": { "error": "MessageTooBig" } } } }
            """));
        var ids = Enumerable.Range(0, 1500).Select(i => $"id-{i}").ToList();

        var notRegistered = await Client(handler).GetNotRegisteredReceiptsAsync(ids, CancellationToken.None);

        Assert.Equal(["gone-1", "gone-1"], notRegistered); // same fake answer for both requests
        Assert.All(handler.Requests, r => Assert.Equal(ExpoPushClient.ReceiptsUri, r.Uri));
        Assert.Equal([1000, 500], handler.Requests.Select(r => r.Body.GetProperty("ids").GetArrayLength()));
    }

    // ---- Helpers -----------------------------------------------------------------------------------------------

    private static ExpoPushClient Client(FakeExpoHandler handler, bool enabled = true, string? accessToken = null) =>
        new(new HttpClient(handler),
            Options.Create(new PushOptions { Enabled = enabled, ExpoAccessToken = accessToken }),
            NullLogger<ExpoPushClient>.Instance);

    private static List<ExpoPushMessage> Messages(int count) =>
        Enumerable.Range(0, count)
            .Select(i => new ExpoPushMessage($"token-{i}", "Title", "Body", new Dictionary<string, object?>()))
            .ToList();

    private static HttpResponseMessage Tickets(params string[] tickets) => Json($$"""{ "data": [{{string.Join(",", tickets)}}] }""");

    private static HttpResponseMessage Json(string json) =>
        new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private sealed record RecordedRequest(HttpMethod Method, Uri? Uri, string? Authorization, JsonElement Body);

    /// <summary>Records each request; <c>respond</c> gets the request number (1-based). Default: every message ok.</summary>
    private sealed class FakeExpoHandler(Func<int, HttpResponseMessage>? respond = null) : HttpMessageHandler
    {
        public List<RecordedRequest> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken)).RootElement;
            Requests.Add(new RecordedRequest(request.Method, request.RequestUri, request.Headers.Authorization?.ToString(), body));

            return respond?.Invoke(Requests.Count)
                   ?? Tickets(Enumerable.Repeat("""{ "status": "ok" }""", body.GetArrayLength()).ToArray());
        }
    }
}
