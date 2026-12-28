using System.Net;
using System.Text.Json;
using FleetSync.IntegrationTests.Auth;
using FleetSync.IntegrationTests.Orders;
using FleetSync.Modules.Payments.Infrastructure.PayHere;
using FleetSync.Modules.Payments.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace FleetSync.IntegrationTests.Payments;

/// <summary>Accepted orders, checkouts and signed PayHere notify forms for the Payments tests.</summary>
internal static class PaymentTestHelpers
{
    /// <summary>Test-only merchant values the factory configures. Not a real merchant or secret.</summary>
    public const string MerchantId = "1211149";
    public const string MerchantSecret = "IntegrationTests-NotReal-0123456789";

    public const string NotifyRoute = "/api/payments/payhere/notify";

    /// <summary>The quotation total of <see cref="CustomerTestHelpers.CreateCompanyOrderAsync"/>'s quoted order.</summary>
    public const decimal QuotedTotal = 27660m;

    public static string Checkout(string orderNumber) => $"/api/customer/orders/{orderNumber}/payments";

    public static async Task<JsonElement> JsonAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;

    /// <summary>A quoted order the customer has accepted: Accepted, awaiting payment.</summary>
    public static async Task<string> AcceptedOrderAsync(AuthApiFactory factory, TestCustomer customer, DateTimeOffset? validUntil = null)
    {
        var number = await CustomerTestHelpers.CreateCompanyOrderAsync(factory, customer, quoted: true, validUntil: validUntil);
        var accepted = await CustomerTestHelpers.ClientFor(factory, customer)
            .PostAsync($"/api/customer/orders/{number}/quotation/accept", null);
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        return number;
    }

    /// <summary>Starts a checkout and returns the payment number PayHere will send back as order_id.</summary>
    public static async Task<string> StartCheckoutAsync(HttpClient client, string orderNumber)
    {
        var response = await client.PostAsync(Checkout(orderNumber), null);
        Assert.True(response.StatusCode is HttpStatusCode.Created or HttpStatusCode.OK, $"Checkout returned {response.StatusCode}.");
        return (await JsonAsync(response)).GetProperty("paymentNumber").GetString()!;
    }

    /// <summary>A notify form as PayHere posts it, signed with the test secret unless <paramref name="md5sig"/> is given.</summary>
    public static FormUrlEncodedContent NotifyForm(
        string paymentNumber,
        string statusCode = "2",
        string amount = "27660.00",
        string currency = "LKR",
        string? paymentId = null,
        string? md5sig = null,
        string? statusMessage = null)
    {
        var fields = new Dictionary<string, string>
        {
            ["merchant_id"] = MerchantId,
            ["order_id"] = paymentNumber,
            ["payment_id"] = paymentId ?? Random.Shared.NextInt64(320_000_000_000, 329_999_999_999).ToString(),
            ["payhere_amount"] = amount,
            ["payhere_currency"] = currency,
            ["status_code"] = statusCode,
            ["md5sig"] = md5sig ?? PayHereSignature.NotifySignature(MerchantId, paymentNumber, amount, currency, statusCode, MerchantSecret),
            ["method"] = "VISA",
            ["status_message"] = statusMessage ?? (statusCode == "2" ? "Successfully completed the payment." : "Payment declined"),
            ["card_holder_name"] = "TEST HOLDER",
            ["card_no"] = "************1292",
            ["card_expiry"] = "12/28",
            ["custom_1"] = "",
        };
        return new FormUrlEncodedContent(fields);
    }

    public static async Task<T> QueryAsync<T>(AuthApiFactory factory, Func<PaymentsDbContext, Task<T>> query)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<PaymentsDbContext>());
    }

    public static async Task<JsonElement> OrderAsync(HttpClient client, string orderNumber) =>
        await JsonAsync(await client.GetAsync($"/api/customer/orders/{orderNumber}"));
}
