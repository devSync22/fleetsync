using System.Net.Http.Json;
using System.Text.Json;
using FleetSync.IntegrationTests.Auth;
using FleetSync.Modules.Orders.Domain;
using FleetSync.Modules.Orders.Infrastructure.Expiry;
using FleetSync.Modules.Orders.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static FleetSync.IntegrationTests.Orders.CustomerTestHelpers;

namespace FleetSync.IntegrationTests.Orders;

/// <summary>
/// The quotation expiry job (DI-46) against PostgreSQL: what it expires, that two runs at once expire an order only
/// once (advisory lock), and that the order's row version settles a race with another change.
/// The timer is off in tests (Orders:QuotationExpiry:Enabled = false); each test runs the job itself.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class QuotationExpiryTests(AuthApiFactory factory)
{
    /// <summary>One run of the job, as the hosted service does it (its own scope).</summary>
    internal static async Task<int> RunJobAsync(AuthApiFactory factory)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<QuotationExpiryRunner>().RunOnceAsync(CancellationToken.None);
    }

    private async Task<T> WithOrdersAsync<T>(Func<OrdersDbContext, Task<T>> query)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<OrdersDbContext>());
    }

    private Task<TransportOrder> LoadAsync(string number) =>
        WithOrdersAsync(db => db.Orders.AsNoTracking().Include(o => o.Quotations).Include(o => o.Events)
            .AsSplitQuery().SingleAsync(o => o.OrderNumber == number));

    private static DateTimeOffset Lapsed => DateTimeOffset.UtcNow.AddMinutes(-5);

    [Fact]
    public async Task Run_ExpiresOnlySentQuotationsPastTheirValidity()
    {
        var customer = await CreateCustomerAsync(factory);
        var due = await CreateCompanyOrderAsync(factory, customer, quoted: true, daysAgo: 2, validUntil: Lapsed);
        var open = await CreateCompanyOrderAsync(factory, customer, quoted: true);
        var accepted = await CreateCompanyOrderAsync(factory, customer, quoted: true, validUntil: DateTimeOffset.UtcNow.AddMinutes(30));
        await ClientFor(factory, customer).PostAsync($"/api/customer/orders/{accepted}/quotation/accept", null);

        var expiredCount = await RunJobAsync(factory);

        Assert.True(expiredCount >= 1);
        var expired = await LoadAsync(due);
        Assert.Equal(OrderStatus.QuotationExpired, expired.Status);
        Assert.Equal(OrderPaymentStatus.NoPayment, expired.PaymentStatus);
        Assert.NotNull(expired.ClosedAt);
        Assert.Equal(QuotationStatus.Expired, expired.Quotations.Single().Status);
        Assert.Single(expired.Events, e => e.Type == OrderEventType.QuotationExpired && e.ActorUserId is null);

        Assert.Equal(OrderStatus.Quoted, (await LoadAsync(open)).Status);
        Assert.Equal(OrderStatus.Accepted, (await LoadAsync(accepted)).Status);

        // The customer sees it as expired, in details and in the list.
        var client = ClientFor(factory, customer);
        var details = JsonDocument.Parse(await client.GetStringAsync($"/api/customer/orders/{due}")).RootElement;
        Assert.Equal("quotation-expired", details.GetProperty("status").GetString());
        var list = JsonDocument.Parse(await client.GetStringAsync("/api/customer/quotations?tab=expired")).RootElement;
        Assert.Equal(due, Assert.Single(list.GetProperty("items").EnumerateArray()).GetProperty("orderNumber").GetString());
    }

    [Fact]
    public async Task TwoRunsAtOnce_ExpireAnOrderOnlyOnce()
    {
        var customer = await CreateCustomerAsync(factory);
        var due = await CreateCompanyOrderAsync(factory, customer, quoted: true, daysAgo: 2, validUntil: Lapsed);

        await Task.WhenAll(RunJobAsync(factory), RunJobAsync(factory));

        var order = await LoadAsync(due);
        Assert.Equal(OrderStatus.QuotationExpired, order.Status);
        Assert.Single(order.Events, e => e.Type == OrderEventType.QuotationExpired);
    }

    [Fact]
    public async Task ARunWithTheLockHeldElsewhere_DoesNothing()
    {
        var customer = await CreateCustomerAsync(factory);
        var due = await CreateCompanyOrderAsync(factory, customer, quoted: true, daysAgo: 2, validUntil: Lapsed);

        await using var scope = factory.Services.CreateAsyncScope();
        var holder = scope.ServiceProvider.GetRequiredService<OrdersDbContext>();
        await holder.Database.OpenConnectionAsync();
        await holder.Database.ExecuteSqlAsync($"SELECT pg_advisory_lock({QuotationExpiryRunner.LockKey})");
        try
        {
            Assert.Equal(0, await RunJobAsync(factory));
            Assert.Equal(OrderStatus.Quoted, (await LoadAsync(due)).Status);
        }
        finally
        {
            await holder.Database.ExecuteSqlAsync($"SELECT pg_advisory_unlock({QuotationExpiryRunner.LockKey})");
            await holder.Database.CloseConnectionAsync();
        }

        Assert.True(await RunJobAsync(factory) >= 1);
        Assert.Equal(OrderStatus.QuotationExpired, (await LoadAsync(due)).Status);
    }

    [Fact]
    public async Task TheOrderRowVersion_LetsOnlyOneOfTwoConcurrentChangesWin()
    {
        var customer = await CreateCustomerAsync(factory);
        var due = await CreateCompanyOrderAsync(factory, customer, quoted: true, daysAgo: 2, validUntil: Lapsed);

        await using var first = factory.Services.CreateAsyncScope();
        await using var second = factory.Services.CreateAsyncScope();
        var a = first.ServiceProvider.GetRequiredService<OrdersDbContext>();
        var b = second.ServiceProvider.GetRequiredService<OrdersDbContext>();
        var orderA = await a.Orders.Include(o => o.Quotations).SingleAsync(o => o.OrderNumber == due);
        var orderB = await b.Orders.Include(o => o.Quotations).SingleAsync(o => o.OrderNumber == due);
        var now = DateTimeOffset.UtcNow;

        orderA.ExpireQuotation(now);
        await a.SaveChangesAsync();
        orderB.ExpireQuotation(now);

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => b.SaveChangesAsync());
        Assert.Single((await LoadAsync(due)).Events, e => e.Type == OrderEventType.QuotationExpired);
    }

    [Fact]
    public async Task AnswerAfterTheJob_Is409Expired()
    {
        var customer = await CreateCustomerAsync(factory);
        var due = await CreateCompanyOrderAsync(factory, customer, quoted: true, daysAgo: 2, validUntil: Lapsed);
        await RunJobAsync(factory);

        var response = await ClientFor(factory, customer)
            .PostAsync($"/api/customer/orders/{due}/quotation/decline", JsonContent.Create(new { reason = "Too late" }));

        Assert.Equal(System.Net.HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("orders.quotation_expired", await response.Content.ReadAsStringAsync());
    }
}
