using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FleetSync.Application.Security;
using FleetSync.IntegrationTests.Auth;
using static FleetSync.IntegrationTests.Auth.StaffTestHelpers;
using static FleetSync.IntegrationTests.Orders.CustomerTestHelpers;

namespace FleetSync.IntegrationTests.Orders;

/// <summary>
/// The customer's quotation endpoints (customer slice 2) against PostgreSQL: view (counted for the coordinator),
/// accept, decline, the Quotations list, who may call them and company scoping. Every test uses customers in a
/// company of their own, so lists and counts only contain that test's orders.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class CustomerQuotationsApiTests(AuthApiFactory factory)
{
    private static string Quotation(string orderNumber) => $"/api/customer/orders/{orderNumber}/quotation";

    private const string List = "/api/customer/quotations";

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;

    private static JsonContent Reason(string? reason) => JsonContent.Create(new { reason });

    /// <summary>A timestamp property as a point in time, so "…21.1877950" and "…21.187795" compare equal.</summary>
    private static DateTimeOffset TimeOf(JsonElement element, string property) =>
        element.GetProperty(property).GetDateTimeOffset();

    // ───────────── View ─────────────

    [Fact]
    public async Task Get_ShowsTheQuotation_WithTheSender_AndCountsTheView()
    {
        var coordinatorId = await CreateCoordinatorAsync(factory, name: "Nimal Perera Test");
        var customer = await CreateCustomerAsync(factory);
        var number = await CreateCompanyOrderAsync(factory, customer, quoted: true, preparedBy: coordinatorId);
        var client = ClientFor(factory, customer);

        var response = await client.GetAsync(Quotation(number));
        await client.GetAsync(Quotation(number));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await JsonAsync(response);
        Assert.Equal(number, body.GetProperty("orderNumber").GetString());
        Assert.Equal("sent", body.GetProperty("status").GetString());
        Assert.Equal(27660m, body.GetProperty("total").GetDecimal());
        Assert.Equal(2, body.GetProperty("lines").GetArrayLength());
        Assert.Equal("Nimal Perera Test", body.GetProperty("sentBy").GetProperty("name").GetString());
        Assert.Equal("Operational Coordinator", body.GetProperty("sentBy").GetProperty("role").GetString());
        Assert.Equal("Nugegoda", body.GetProperty("order").GetProperty("pickup").GetProperty("city").GetString());
        Assert.False(body.TryGetProperty("viewCount", out _));

        // Every GET counts; the coordinator sees both, and the history has one "opened" entry.
        var coordinator = OrdersTestHelpers.ClientFor(factory, FleetSyncRoles.Coordinator);
        var seen = await JsonAsync(await coordinator.GetAsync($"/api/orders/{number}/quotation"));
        Assert.Equal(2, seen.GetProperty("quotation").GetProperty("viewCount").GetInt32());
        var history = (await JsonAsync(await client.GetAsync($"/api/customer/orders/{number}"))).GetProperty("history");
        Assert.Single(history.EnumerateArray(), e => e.GetProperty("type").GetString() == "quotation-opened");
    }

    [Fact]
    public async Task Get_UnknownSender_HasNoSentBy()
    {
        var customer = await CreateCustomerAsync(factory);
        var number = await CreateCompanyOrderAsync(factory, customer, quoted: true);

        var body = await JsonAsync(await ClientFor(factory, customer).GetAsync(Quotation(number)));

        Assert.Equal(JsonValueKind.Null, body.GetProperty("sentBy").ValueKind);
    }

    [Fact]
    public async Task Get_PendingOrder_Is404NoQuotation()
    {
        var customer = await CreateCustomerAsync(factory);
        var number = await CreateCompanyOrderAsync(factory, customer);

        var response = await ClientFor(factory, customer).GetAsync(Quotation(number));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("orders.no_quotation", (await JsonAsync(response)).GetProperty("errorCode").GetString());
    }

    [Fact]
    public async Task Get_PastItsValidity_ShowsExpired_AndDoesNotCountAView()
    {
        var customer = await CreateCustomerAsync(factory);
        var number = await CreateCompanyOrderAsync(factory, customer, quoted: true, daysAgo: 2, validUntil: DateTimeOffset.UtcNow.AddMinutes(-5));

        var body = await JsonAsync(await ClientFor(factory, customer).GetAsync(Quotation(number)));

        Assert.Equal("expired", body.GetProperty("status").GetString());
        var seen = await JsonAsync(await OrdersTestHelpers.ClientFor(factory, FleetSyncRoles.Coordinator).GetAsync($"/api/orders/{number}/quotation"));
        Assert.Equal(0, seen.GetProperty("quotation").GetProperty("viewCount").GetInt32());
    }

    // ───────────── Accept ─────────────

    [Fact]
    public async Task Accept_MakesTheOrderAccepted_AwaitingPayment_AndRepeatingItIsUnchanged()
    {
        var customer = await CreateCustomerAsync(factory);
        var number = await CreateCompanyOrderAsync(factory, customer, quoted: true);
        var client = ClientFor(factory, customer);

        var first = await client.PostAsync($"{Quotation(number)}/accept", null);
        var again = await client.PostAsync($"{Quotation(number)}/accept", null);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var body = await JsonAsync(first);
        Assert.Equal("accepted", body.GetProperty("status").GetString());
        Assert.Equal("accepted", body.GetProperty("orderStatus").GetString());
        Assert.Equal("awaiting-payment", body.GetProperty("paymentStatus").GetString());
        Assert.Equal(JsonValueKind.String, body.GetProperty("respondedAt").ValueKind);

        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        // Compared as times, not text: the same instant may be written with a different number of fraction digits.
        Assert.Equal(TimeOf(body, "respondedAt"), TimeOf(await JsonAsync(again), "respondedAt"));

        var order = await JsonAsync(await client.GetAsync($"/api/customer/orders/{number}"));
        Assert.Equal("accepted", order.GetProperty("status").GetString());
        Assert.Single(order.GetProperty("history").EnumerateArray(), e => e.GetProperty("type").GetString() == "quotation-accepted");
    }

    [Fact]
    public async Task Accept_PastItsValidity_Is409Expired_BeforeAndAfterTheJob()
    {
        var customer = await CreateCustomerAsync(factory);
        var number = await CreateCompanyOrderAsync(factory, customer, quoted: true, daysAgo: 2, validUntil: DateTimeOffset.UtcNow.AddMinutes(-5));
        var client = ClientFor(factory, customer);

        var beforeJob = await client.PostAsync($"{Quotation(number)}/accept", null);
        await QuotationExpiryTests.RunJobAsync(factory);
        var afterJob = await client.PostAsync($"{Quotation(number)}/accept", null);

        foreach (var response in new[] { beforeJob, afterJob })
        {
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal("orders.quotation_expired", (await JsonAsync(response)).GetProperty("errorCode").GetString());
        }
    }

    [Fact]
    public async Task Accept_AfterDeclining_Is409Answered()
    {
        var customer = await CreateCustomerAsync(factory);
        var number = await CreateCompanyOrderAsync(factory, customer, quoted: true);
        var client = ClientFor(factory, customer);
        await client.PostAsync($"{Quotation(number)}/decline", Reason("Too expensive"));

        var response = await client.PostAsync($"{Quotation(number)}/accept", null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var body = await JsonAsync(response);
        Assert.Equal("orders.quotation_answered", body.GetProperty("errorCode").GetString());
        Assert.Equal("declined", body.GetProperty("quotationStatus").GetString());
    }

    // ───────────── Decline ─────────────

    [Fact]
    public async Task Decline_ClosesTheOrder_WithTheTrimmedReason_AndRepeatingItIsUnchanged()
    {
        var customer = await CreateCustomerAsync(factory);
        var number = await CreateCompanyOrderAsync(factory, customer, quoted: true);
        var client = ClientFor(factory, customer);

        var first = await client.PostAsync($"{Quotation(number)}/decline", Reason("  Found a cheaper option  "));
        var again = await client.PostAsync($"{Quotation(number)}/decline", Reason("Another reason"));

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var body = await JsonAsync(first);
        Assert.Equal("declined", body.GetProperty("status").GetString());
        Assert.Equal("declined", body.GetProperty("orderStatus").GetString());
        Assert.Equal("no-payment", body.GetProperty("paymentStatus").GetString());
        Assert.Equal("Found a cheaper option", body.GetProperty("declineReason").GetString());

        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        var repeated = await JsonAsync(again);
        Assert.Equal("Found a cheaper option", repeated.GetProperty("declineReason").GetString());
        Assert.Equal(TimeOf(body, "respondedAt"), TimeOf(repeated, "respondedAt"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    [InlineData("501")]
    public async Task Decline_WithoutAReason_OrTooLong_Is400(string? reason)
    {
        var customer = await CreateCustomerAsync(factory);
        var number = await CreateCompanyOrderAsync(factory, customer, quoted: true);
        var text = reason == "501" ? new string('a', 501) : reason;

        var response = await ClientFor(factory, customer).PostAsync($"{Quotation(number)}/decline", Reason(text));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await JsonAsync(response);
        Assert.Equal("validation_failed", body.GetProperty("errorCode").GetString());
        Assert.True(body.GetProperty("errors").TryGetProperty("reason", out _));
    }

    [Fact]
    public async Task Decline_AfterAccepting_Is409Answered_AndPastItsValidity_Is409Expired()
    {
        var customer = await CreateCustomerAsync(factory);
        var accepted = await CreateCompanyOrderAsync(factory, customer, quoted: true);
        var late = await CreateCompanyOrderAsync(factory, customer, quoted: true, daysAgo: 2, validUntil: DateTimeOffset.UtcNow.AddMinutes(-5));
        var client = ClientFor(factory, customer);
        await client.PostAsync($"{Quotation(accepted)}/accept", null);

        var answered = await client.PostAsync($"{Quotation(accepted)}/decline", Reason("Changed my mind"));
        var expired = await client.PostAsync($"{Quotation(late)}/decline", Reason("Too late"));

        Assert.Equal("orders.quotation_answered", (await JsonAsync(answered)).GetProperty("errorCode").GetString());
        Assert.Equal(HttpStatusCode.Conflict, expired.StatusCode);
        Assert.Equal("orders.quotation_expired", (await JsonAsync(expired)).GetProperty("errorCode").GetString());
    }

    // ───────────── Who may call ─────────────

    private static IEnumerable<HttpRequestMessage> EveryEndpoint(string number) =>
    [
        new(HttpMethod.Get, Quotation(number)),
        new(HttpMethod.Post, $"{Quotation(number)}/accept"),
        new(HttpMethod.Post, $"{Quotation(number)}/decline") { Content = Reason("No thanks") },
        new(HttpMethod.Get, List),
    ];

    [Fact]
    public async Task NoToken_Is401_OnEveryEndpoint()
    {
        foreach (var request in EveryEndpoint("ORD-1049"))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().SendAsync(request)).StatusCode);
        }
    }

    [Theory]
    [InlineData(FleetSyncRoles.Coordinator)]
    [InlineData(FleetSyncRoles.Driver)]
    [InlineData(FleetSyncRoles.Owner)]
    public async Task OtherRoles_Are403_OnEveryEndpoint(string role)
    {
        var client = OrdersTestHelpers.ClientFor(factory, role);

        foreach (var request in EveryEndpoint("ORD-1049"))
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(request)).StatusCode);
        }
    }

    [Fact]
    public async Task CustomerWithoutACompany_Is403ProfileMissing_OnEveryEndpoint()
    {
        var client = ClientFor(factory, await CreateCustomerAsync(factory, withCompany: false));

        foreach (var request in EveryEndpoint("ORD-1049"))
        {
            var response = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.Equal("orders.customer_profile_missing", (await JsonAsync(response)).GetProperty("errorCode").GetString());
        }
    }

    [Fact]
    public async Task AnotherCompanysQuotation_Is404_AndCannotBeAnswered()
    {
        var owner = await CreateCustomerAsync(factory);
        var number = await CreateCompanyOrderAsync(factory, owner, quoted: true);
        var other = ClientFor(factory, await CreateCustomerAsync(factory));

        foreach (var request in EveryEndpoint(number).Take(3))
        {
            var response = await other.SendAsync(request);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal("orders.not_found", (await JsonAsync(response)).GetProperty("errorCode").GetString());
        }

        var list = await JsonAsync(await other.GetAsync($"{List}?tab=all"));
        Assert.Equal(0, list.GetProperty("totalCount").GetInt32());

        // Still open for its own company.
        var mine = await JsonAsync(await ClientFor(factory, owner).GetAsync(Quotation(number)));
        Assert.Equal("sent", mine.GetProperty("status").GetString());
    }

    [Fact]
    public async Task UnknownOrder_Is404()
    {
        var response = await ClientFor(factory, await CreateCustomerAsync(factory)).PostAsync($"{Quotation("ORD-0000001")}/accept", null);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("orders.not_found", (await JsonAsync(response)).GetProperty("errorCode").GetString());
    }

    // ───────────── Quotations list ─────────────

    [Fact]
    public async Task List_HasTabCounts_SortsEachTab_AndPages()
    {
        var customer = await CreateCustomerAsync(factory);
        var client = ClientFor(factory, customer);
        var now = DateTimeOffset.UtcNow;
        var later = await CreateCompanyOrderAsync(factory, customer, quoted: true, validUntil: now.AddDays(2));
        var sooner = await CreateCompanyOrderAsync(factory, customer, quoted: true, validUntil: now.AddHours(3));
        var accepted = await CreateCompanyOrderAsync(factory, customer, quoted: true);
        var declined = await CreateCompanyOrderAsync(factory, customer, quoted: true);
        var lapsed = await CreateCompanyOrderAsync(factory, customer, quoted: true, daysAgo: 2, validUntil: now.AddMinutes(-5));
        await CreateCompanyOrderAsync(factory, customer); // pending review: no quotation, not listed
        await client.PostAsync($"{Quotation(accepted)}/accept", null);
        await client.PostAsync($"{Quotation(declined)}/decline", Reason("No"));

        var awaiting = await JsonAsync(await client.GetAsync(List));
        var firstPage = await JsonAsync(await client.GetAsync($"{List}?tab=awaiting&pageSize=1"));
        var secondPage = await JsonAsync(await client.GetAsync($"{List}?tab=awaiting&pageSize=1&page=2"));
        var expired = await JsonAsync(await client.GetAsync($"{List}?tab=expired"));

        var counts = awaiting.GetProperty("tabCounts");
        Assert.Equal(2, counts.GetProperty("awaiting").GetInt32());
        Assert.Equal(1, counts.GetProperty("accepted").GetInt32());
        Assert.Equal(1, counts.GetProperty("declined").GetInt32());
        Assert.Equal(1, counts.GetProperty("expired").GetInt32());
        Assert.Equal(5, counts.GetProperty("all").GetInt32());

        // Awaiting (the default tab): soonest to expire first, across pages.
        Assert.Equal([sooner, later], awaiting.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("orderNumber").GetString()));
        Assert.Equal(sooner, firstPage.GetProperty("items")[0].GetProperty("orderNumber").GetString());
        Assert.Equal(later, secondPage.GetProperty("items")[0].GetProperty("orderNumber").GetString());
        Assert.Equal(2, firstPage.GetProperty("totalCount").GetInt32());
        Assert.Equal(sooner, secondPage.GetProperty("soonestAwaiting").GetProperty("orderNumber").GetString());

        // A sent quotation past its validity is already in Expired, before the job runs.
        var row = Assert.Single(expired.GetProperty("items").EnumerateArray());
        Assert.Equal(lapsed, row.GetProperty("orderNumber").GetString());
        Assert.Equal("expired", row.GetProperty("status").GetString());
        Assert.Equal(27660m, row.GetProperty("total").GetDecimal());
    }

    [Fact]
    public async Task List_WithNothingAwaiting_HasNoSoonest_AndBadQueriesAre400()
    {
        var client = ClientFor(factory, await CreateCustomerAsync(factory));

        var empty = await JsonAsync(await client.GetAsync(List));

        Assert.Equal(JsonValueKind.Null, empty.GetProperty("soonestAwaiting").ValueKind);
        Assert.Equal(0, empty.GetProperty("totalCount").GetInt32());
        foreach (var query in new[] { "?tab=pending", "?page=0", "?pageSize=101" })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(List + query)).StatusCode);
        }
    }
}
