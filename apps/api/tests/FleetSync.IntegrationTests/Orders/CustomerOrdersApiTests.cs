using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FleetSync.Application.Security;
using FleetSync.IntegrationTests.Auth;
using FleetSync.Modules.Orders.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static FleetSync.IntegrationTests.Orders.CustomerTestHelpers;

namespace FleetSync.IntegrationTests.Orders;

/// <summary>
/// The customer's order endpoints (/api/customer/orders) against PostgreSQL: placing an order, My orders, order
/// details, who may call them and company-wide ownership. Every test uses customers in a new company of their own,
/// so lists and counts only contain that test's orders.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class CustomerOrdersApiTests(AuthApiFactory factory)
{
    private const string Route = "/api/customer/orders";

    /// <summary>A New order form that passes every rule.</summary>
    private static object ValidOrder(DateTimeOffset? pickupAt = null) => new
    {
        pickup = new { address = "No. 82, Aluthmawatha Road", city = "Colombo 15", contactName = "Dilini Perera", contactPhone = "077 214 5590" },
        pickupAt = pickupAt ?? DateTimeOffset.UtcNow.AddDays(3),
        destination = new { address = "Lanka Tiles showroom, Wakwella Road", city = "Galle", contactName = "Nadeesha Fernando", contactPhone = "091 222 4410" },
        deliverBy = (pickupAt ?? DateTimeOffset.UtcNow.AddDays(3)).AddHours(6),
        cargo = new
        {
            cargoType = "Ceramic tiles",
            packing = "pallets",
            weightKg = 8000,
            unitsCount = 16,
            unitsDetail = "1.2 × 1.0 m",
            description = "Floor tiles in boxes on 16 pallets",
            handling = new[] { "fragile", "keep-upright" },
            note = "Call 30 minutes before arriving.",
        },
    };

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;

    // ───────────── Place, then see it ─────────────

    [Fact]
    public async Task Place_Returns201_ThenTheOrderIsInMyOrdersAndDetails()
    {
        var customer = await CreateCustomerAsync(factory);
        var client = ClientFor(factory, customer);

        var placed = await client.PostAsJsonAsync(Route, ValidOrder());

        Assert.Equal(HttpStatusCode.Created, placed.StatusCode);
        var body = await JsonAsync(placed);
        var number = body.GetProperty("orderNumber").GetString()!;
        Assert.StartsWith("ORD-", number);
        Assert.Equal("pending-review", body.GetProperty("status").GetString());
        Assert.Equal($"{Route}/{number}", placed.Headers.Location!.OriginalString);

        var list = await JsonAsync(await client.GetAsync(Route));
        var item = Assert.Single(list.GetProperty("items").EnumerateArray());
        Assert.Equal(number, item.GetProperty("orderNumber").GetString());
        Assert.Equal("Colombo 15", item.GetProperty("pickupCity").GetString());
        Assert.Equal("Galle", item.GetProperty("destinationCity").GetString());
        Assert.Equal("Ceramic tiles", item.GetProperty("cargoType").GetString());
        Assert.Equal("pallets", item.GetProperty("packing").GetString());
        Assert.Equal(8000m, item.GetProperty("weightKg").GetDecimal());
        Assert.Equal(16, item.GetProperty("unitsCount").GetInt32());
        Assert.Equal("not-due", item.GetProperty("paymentStatus").GetString());
        Assert.Equal(JsonValueKind.Null, item.GetProperty("amount").ValueKind);
        Assert.Equal(1, list.GetProperty("tabCounts").GetProperty("pending-review").GetInt32());

        var details = await JsonAsync(await client.GetAsync($"{Route}/{number}"));
        // The company and contact come from the account, not the request.
        var contact = details.GetProperty("customer");
        Assert.Equal(customer.CompanyName, contact.GetProperty("companyName").GetString());
        Assert.Equal(customer.FullName, contact.GetProperty("contactName").GetString());
        Assert.Equal(customer.Email, contact.GetProperty("contactEmail").GetString());
        Assert.Equal("077 214 5590", contact.GetProperty("contactPhone").GetString());
        Assert.Equal("Nadeesha Fernando", details.GetProperty("destination").GetProperty("contactName").GetString());
        // Stop phones are saved in one form: "091 222 4410" → "0912224410".
        Assert.Equal("0912224410", details.GetProperty("destination").GetProperty("contactPhone").GetString());
        var cargo = details.GetProperty("cargo");
        Assert.Equal("Ceramic tiles", cargo.GetProperty("cargoType").GetString());
        Assert.Equal("Floor tiles in boxes on 16 pallets", cargo.GetProperty("description").GetString());
        Assert.Equal(["fragile", "keep-upright"], cargo.GetProperty("handling").EnumerateArray().Select(h => h.GetString()));
        Assert.Equal(JsonValueKind.Null, details.GetProperty("quotation").ValueKind);
        Assert.Equal(JsonValueKind.Null, details.GetProperty("tripNumber").ValueKind);
        Assert.Equal("submitted", Assert.Single(details.GetProperty("history").EnumerateArray()).GetProperty("type").GetString());
        Assert.False(details.TryGetProperty("draft", out _));

        // Stored for the caller's company and user.
        var stored = await WithOrdersAsync(db => db.Orders.AsNoTracking().SingleAsync(o => o.OrderNumber == number));
        Assert.Equal(customer.CompanyId, stored.CustomerCompanyId);
        Assert.Equal(customer.UserId, stored.CustomerUserId);
        Assert.Equal("Fragile, keep upright", stored.Cargo.Handling);
    }

    [Fact]
    public async Task PlacedOrder_StillWorksOnTheCoordinatorSide()
    {
        var customer = await CreateCustomerAsync(factory);
        var placed = await JsonAsync(await ClientFor(factory, customer).PostAsJsonAsync(Route, ValidOrder()));
        var number = placed.GetProperty("orderNumber").GetString();

        var coordinator = OrdersTestHelpers.ClientFor(factory, FleetSyncRoles.Coordinator);
        var details = await coordinator.GetAsync($"/api/orders/{number}");
        var list = await JsonAsync(await coordinator.GetAsync($"/api/orders?search={customer.CompanyName}"));

        Assert.Equal(HttpStatusCode.OK, details.StatusCode);
        var cargo = (await JsonAsync(details)).GetProperty("cargo");
        Assert.Equal("Fragile, keep upright", cargo.GetProperty("handling").GetString());
        Assert.Equal(number, Assert.Single(list.GetProperty("items").EnumerateArray()).GetProperty("orderNumber").GetString());
    }

    [Fact]
    public async Task ColleaguesInTheSameCompany_SeeEachOthersOrders()
    {
        var placer = await CreateCustomerAsync(factory);
        var colleague = await CreateCustomerAsync(factory, sameCompanyAs: placer);
        var number = (await JsonAsync(await ClientFor(factory, placer).PostAsJsonAsync(Route, ValidOrder())))
            .GetProperty("orderNumber").GetString();

        var response = await ClientFor(factory, colleague).GetAsync($"{Route}/{number}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    // ───────────── Validation ─────────────

    [Fact]
    public async Task Place_InvalidForm_Returns400_WithEveryFieldError()
    {
        var client = ClientFor(factory, await CreateCustomerAsync(factory));
        var form = new
        {
            pickup = new { address = "", city = "Colombo 15", contactName = "Dilini", contactPhone = "12345" },
            pickupAt = DateTimeOffset.UtcNow.AddHours(-1),
            destination = new { address = "Galle", city = "Galle", contactName = "Nadeesha", contactPhone = "0912224410" },
            cargo = new { cargoType = "Ceramic tiles", packing = "crates", weightKg = 0, unitsCount = 2.5, handling = new[] { "fragile", "fragile" } },
        };

        var response = await client.PostAsJsonAsync(Route, form);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await JsonAsync(response);
        Assert.Equal("validation_failed", body.GetProperty("errorCode").GetString());
        var fields = body.GetProperty("errors").EnumerateObject().Select(e => e.Name).ToHashSet();
        Assert.Superset(
            new HashSet<string> { "pickup.address", "pickup.contactPhone", "pickupAt", "cargo.packing", "cargo.weightKg", "cargo.unitsCount", "cargo.handling" },
            fields);
        Assert.Equal(7, fields.Count);
    }

    [Fact]
    public async Task Place_DeliverByBeforePickup_Returns400()
    {
        var client = ClientFor(factory, await CreateCustomerAsync(factory));
        var pickupAt = DateTimeOffset.UtcNow.AddDays(2);
        var form = JsonSerializer.SerializeToNode(ValidOrder(pickupAt), JsonSerializerOptions.Web)!;
        form["deliverBy"] = pickupAt.AddHours(-2);

        var response = await client.PostAsJsonAsync(Route, form);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await JsonAsync(response)).GetProperty("errors").TryGetProperty("deliverBy", out _));
    }

    [Fact]
    public async Task List_BadQuery_Returns400()
    {
        var client = ClientFor(factory, await CreateCustomerAsync(factory));

        foreach (var query in new[] { "?tab=everything", "?period=forever", "?pageSize=101", "?page=0" })
        {
            var response = await client.GetAsync(Route + query);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
    }

    // ───────────── Who may call ─────────────

    public static TheoryData<string, string> Endpoints => new()
    {
        { "GET", Route },
        { "GET", $"{Route}/ORD-1049" },
        { "POST", Route },
    };

    private static HttpRequestMessage Request(string method, string path) =>
        method == "POST"
            ? new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(ValidOrder()) }
            : new HttpRequestMessage(HttpMethod.Get, path);

    [Theory]
    [MemberData(nameof(Endpoints))]
    public async Task NoToken_Returns401(string method, string path)
    {
        var response = await factory.CreateClient().SendAsync(Request(method, path));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData(FleetSyncRoles.Coordinator)]
    [InlineData(FleetSyncRoles.Driver)]
    [InlineData(FleetSyncRoles.Owner)]
    public async Task OtherRoles_Return403_OnEveryEndpoint(string role)
    {
        var client = OrdersTestHelpers.ClientFor(factory, role);

        foreach (var (method, path) in new[] { ("GET", Route), ("GET", $"{Route}/ORD-1049"), ("POST", Route) })
        {
            var response = await client.SendAsync(Request(method, path));
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }
    }

    [Fact]
    public async Task CustomerRole_WithoutACustomerRecord_Returns403ProfileMissing()
    {
        // A valid customer token for a user the Auth module has no customer record for.
        var client = OrdersTestHelpers.ClientFor(factory, FleetSyncRoles.Customer);

        await AssertProfileMissingAsync(client);
    }

    [Fact]
    public async Task CustomerWithoutCompany_Returns403ProfileMissing()
    {
        await AssertProfileMissingAsync(ClientFor(factory, await CreateCustomerAsync(factory, withCompany: false)));
    }

    [Fact]
    public async Task DeactivatedCustomer_Returns403ProfileMissing()
    {
        // The token is still valid for up to 15 minutes; the lookup sees the account was deactivated.
        await AssertProfileMissingAsync(ClientFor(factory, await CreateCustomerAsync(factory, active: false)));
    }

    private static async Task AssertProfileMissingAsync(HttpClient client)
    {
        foreach (var (method, path) in new[] { ("GET", Route), ("GET", $"{Route}/ORD-1049"), ("POST", Route) })
        {
            var response = await client.SendAsync(Request(method, path));
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.Equal("orders.customer_profile_missing", (await JsonAsync(response)).GetProperty("errorCode").GetString());
        }
    }

    // ───────────── Ownership ─────────────

    [Fact]
    public async Task AnotherCompanysOrder_Is404_AndNotInMyList()
    {
        var owner = await CreateCustomerAsync(factory);
        var other = await CreateCustomerAsync(factory);
        var theirs = await CreateCompanyOrderAsync(factory, owner);
        var client = ClientFor(factory, other);

        var details = await client.GetAsync($"{Route}/{theirs}");
        var list = await JsonAsync(await client.GetAsync(Route));

        Assert.Equal(HttpStatusCode.NotFound, details.StatusCode);
        Assert.Equal("orders.not_found", (await JsonAsync(details)).GetProperty("errorCode").GetString());
        Assert.Equal(0, list.GetProperty("totalCount").GetInt32());
        Assert.Empty(list.GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task UnknownOrder_Is404()
    {
        var response = await ClientFor(factory, await CreateCustomerAsync(factory)).GetAsync($"{Route}/ORD-0000001");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("orders.not_found", (await JsonAsync(response)).GetProperty("errorCode").GetString());
    }

    // ───────────── My orders: tabs, paging, search, period ─────────────

    [Fact]
    public async Task List_Pages_NewestFirst_WithTabCounts()
    {
        var customer = await CreateCustomerAsync(factory);
        var oldest = await CreateCompanyOrderAsync(factory, customer, daysAgo: 3);
        await CreateCompanyOrderAsync(factory, customer, daysAgo: 2);
        var quoted = await CreateCompanyOrderAsync(factory, customer, quoted: true, daysAgo: 1);
        var newest = await CreateCompanyOrderAsync(factory, customer);
        var client = ClientFor(factory, customer);

        var first = await JsonAsync(await client.GetAsync($"{Route}?pageSize=3"));
        var second = await JsonAsync(await client.GetAsync($"{Route}?pageSize=3&page=2"));

        Assert.Equal(4, first.GetProperty("totalCount").GetInt32());
        Assert.Equal(3, first.GetProperty("pageSize").GetInt32());
        Assert.Equal(newest, first.GetProperty("items")[0].GetProperty("orderNumber").GetString());
        Assert.Equal(quoted, first.GetProperty("items")[1].GetProperty("orderNumber").GetString());
        Assert.Equal(oldest, Assert.Single(second.GetProperty("items").EnumerateArray()).GetProperty("orderNumber").GetString());

        var counts = first.GetProperty("tabCounts");
        Assert.Equal(4, counts.GetProperty("all").GetInt32());
        Assert.Equal(3, counts.GetProperty("pending-review").GetInt32());
        Assert.Equal(1, counts.GetProperty("quoted").GetInt32());
        Assert.Equal(0, counts.GetProperty("in-progress").GetInt32());
        Assert.Equal(0, counts.GetProperty("completed").GetInt32());
        Assert.Equal(0, counts.GetProperty("declined").GetInt32());
    }

    [Fact]
    public async Task List_FiltersByTab_AndShowsTheQuotedAmount()
    {
        var customer = await CreateCustomerAsync(factory);
        await CreateCompanyOrderAsync(factory, customer);
        var quoted = await CreateCompanyOrderAsync(factory, customer, quoted: true);

        var body = await JsonAsync(await ClientFor(factory, customer).GetAsync($"{Route}?tab=quoted"));

        var item = Assert.Single(body.GetProperty("items").EnumerateArray());
        Assert.Equal(quoted, item.GetProperty("orderNumber").GetString());
        Assert.Equal("quoted", item.GetProperty("status").GetString());
        Assert.Equal(27660m, item.GetProperty("amount").GetDecimal());
        Assert.Equal(1, body.GetProperty("totalCount").GetInt32());
    }

    [Fact]
    public async Task List_SearchesOrderNumberAndCity_AndFiltersByPeriod()
    {
        var customer = await CreateCustomerAsync(factory);
        var kandy = await CreateCompanyOrderAsync(factory, customer, destinationCity: "Kandy");
        var old = await CreateCompanyOrderAsync(factory, customer, daysAgo: 40);
        var client = ClientFor(factory, customer);

        var byCity = await JsonAsync(await client.GetAsync($"{Route}?search=kand"));
        var byNumber = await JsonAsync(await client.GetAsync($"{Route}?search={old.ToLowerInvariant()}"));
        var lastMonth = await JsonAsync(await client.GetAsync($"{Route}?period=last-30-days"));
        var allTime = await JsonAsync(await client.GetAsync($"{Route}?period=all-time"));

        Assert.Equal(kandy, Assert.Single(byCity.GetProperty("items").EnumerateArray()).GetProperty("orderNumber").GetString());
        Assert.Equal(old, Assert.Single(byNumber.GetProperty("items").EnumerateArray()).GetProperty("orderNumber").GetString());
        Assert.Equal(kandy, Assert.Single(lastMonth.GetProperty("items").EnumerateArray()).GetProperty("orderNumber").GetString());
        Assert.Equal(1, lastMonth.GetProperty("tabCounts").GetProperty("all").GetInt32());
        Assert.Equal(2, allTime.GetProperty("totalCount").GetInt32());
    }

    [Fact]
    public async Task Details_ShowTheQuotation_WithoutViewCounts()
    {
        var customer = await CreateCustomerAsync(factory);
        var number = await CreateCompanyOrderAsync(factory, customer, quoted: true);

        var details = await JsonAsync(await ClientFor(factory, customer).GetAsync($"{Route}/{number.ToLowerInvariant()}"));

        Assert.Equal(27660m, details.GetProperty("amount").GetDecimal());
        var quotation = details.GetProperty("quotation");
        Assert.Equal("sent", quotation.GetProperty("status").GetString());
        Assert.Equal(2, quotation.GetProperty("lines").GetArrayLength());
        Assert.False(quotation.TryGetProperty("viewCount", out _));
        Assert.False(quotation.TryGetProperty("lastViewedAt", out _));
    }

    private async Task<T> WithOrdersAsync<T>(Func<OrdersDbContext, Task<T>> query)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<OrdersDbContext>());
    }
}
