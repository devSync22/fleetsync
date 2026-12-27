using System.Net;
using System.Text.Json;
using FleetSync.Application.Security;
using FleetSync.IntegrationTests.Auth;
using FleetSync.IntegrationTests.Orders;
using FleetSync.Modules.Payments.Application.Notify;
using FleetSync.Modules.Payments.Domain;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using static FleetSync.IntegrationTests.Orders.CustomerTestHelpers;
using static FleetSync.IntegrationTests.Payments.PaymentTestHelpers;

namespace FleetSync.IntegrationTests.Payments;

/// <summary>
/// Payments slice 1 against PostgreSQL (payments-module-plan.md §4): checkout, PayHere's notify, the result page,
/// payment history with KPIs, who may call them and company scoping. Every test uses customers in a company of
/// their own, so histories and KPIs only contain that test's payments.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class PaymentsApiTests(AuthApiFactory factory)
{
    // ───────────── Checkout ─────────────

    [Fact]
    public async Task Checkout_StartsAPendingAttempt_WithASignedPayHerePayload()
    {
        var customer = await CreateCustomerAsync(factory);
        var number = await AcceptedOrderAsync(factory, customer);

        var response = await ClientFor(factory, customer).PostAsync(Checkout(number), null);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await JsonAsync(response);
        var paymentNumber = body.GetProperty("paymentNumber").GetString()!;
        Assert.Matches(@"^PAY-\d{4}-\d{6,}$", paymentNumber);
        Assert.Equal($"/api/customer/payments/{paymentNumber}", response.Headers.Location?.OriginalString);
        Assert.Equal("pending", body.GetProperty("status").GetString());
        Assert.Equal(QuotedTotal, body.GetProperty("amount").GetDecimal());

        var checkout = body.GetProperty("checkout");
        Assert.Equal(MerchantId, checkout.GetProperty("merchant_id").GetString());
        Assert.Equal(paymentNumber, checkout.GetProperty("order_id").GetString());
        Assert.Equal("27660.00", checkout.GetProperty("amount").GetString());
        Assert.Equal(
            Modules.Payments.Infrastructure.PayHere.PayHereSignature.CheckoutHash(MerchantId, paymentNumber, QuotedTotal, "LKR", MerchantSecret),
            checkout.GetProperty("hash").GetString());
        Assert.Equal(customer.Email, checkout.GetProperty("email").GetString());
        // The secret never leaves the server.
        Assert.DoesNotContain(MerchantSecret, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Checkout_Again_ReusesTheOpenAttempt_With200()
    {
        var customer = await CreateCustomerAsync(factory);
        var number = await AcceptedOrderAsync(factory, customer);
        var client = ClientFor(factory, customer);

        var first = await JsonAsync(await client.PostAsync(Checkout(number), null));
        var again = await client.PostAsync(Checkout(number), null);

        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(first.GetProperty("paymentNumber").GetString(), (await JsonAsync(again)).GetProperty("paymentNumber").GetString());
        Assert.Equal(1, await QueryAsync(factory, db => db.Payments.CountAsync(p => p.OrderNumber == number)));
    }

    [Fact]
    public async Task Checkout_AfterTheTimeout_ExpiresTheOldAttempt_AndStartsANewOne()
    {
        var customer = await CreateCustomerAsync(factory);
        var number = await AcceptedOrderAsync(factory, customer);
        var client = ClientFor(factory, customer);
        var old = await StartCheckoutAsync(client, number);
        await QueryAsync(factory, db => db.Database.ExecuteSqlInterpolatedAsync(
            $"""UPDATE payments."Payments" SET "CreatedAt" = now() - interval '1 hour' WHERE "PaymentNumber" = {old}"""));

        var response = await client.PostAsync(Checkout(number), null);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.NotEqual(old, (await JsonAsync(response)).GetProperty("paymentNumber").GetString());
        Assert.Equal(PaymentStatus.Expired, await QueryAsync(factory, db => db.Payments.Where(p => p.PaymentNumber == old).Select(p => p.Status).SingleAsync()));
    }

    [Fact]
    public async Task Checkout_QuotedButNotAccepted_Is409NotPayable()
    {
        var customer = await CreateCustomerAsync(factory);
        var number = await CreateCompanyOrderAsync(factory, customer, quoted: true);

        var response = await ClientFor(factory, customer).PostAsync(Checkout(number), null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var body = await JsonAsync(response);
        Assert.Equal("payments.not_payable", body.GetProperty("errorCode").GetString());
        Assert.Equal("quoted", body.GetProperty("orderStatus").GetString());
    }

    [Fact]
    public async Task Checkout_AcceptedQuotationPastItsValidity_Is409Expired_DI47()
    {
        var customer = await CreateCustomerAsync(factory);
        var number = await AcceptedOrderAsync(factory, customer, validUntil: DateTimeOffset.UtcNow.AddSeconds(5));
        await Task.Delay(TimeSpan.FromSeconds(6));

        var response = await ClientFor(factory, customer).PostAsync(Checkout(number), null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("payments.quotation_expired", (await JsonAsync(response)).GetProperty("errorCode").GetString());
    }

    [Fact]
    public async Task Checkout_PaidOrder_Is409AlreadyPaid()
    {
        var customer = await CreateCustomerAsync(factory);
        var number = await AcceptedOrderAsync(factory, customer);
        var client = ClientFor(factory, customer);
        var payment = await StartCheckoutAsync(client, number);
        Assert.Equal(HttpStatusCode.OK, (await factory.CreateClient().PostAsync(NotifyRoute, NotifyForm(payment))).StatusCode);

        var response = await client.PostAsync(Checkout(number), null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("payments.already_paid", (await JsonAsync(response)).GetProperty("errorCode").GetString());
    }

    [Fact]
    public async Task Checkout_AnotherCompanysOrder_Is404()
    {
        var owner = await CreateCustomerAsync(factory);
        var number = await AcceptedOrderAsync(factory, owner);
        var stranger = await CreateCustomerAsync(factory);

        var response = await ClientFor(factory, stranger).PostAsync(Checkout(number), null);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("orders.not_found", (await JsonAsync(response)).GetProperty("errorCode").GetString());
    }

    [Fact]
    public async Task Checkout_UnknownOrder_Is404()
    {
        var customer = await CreateCustomerAsync(factory);

        var response = await ClientFor(factory, customer).PostAsync(Checkout("ORD-999999"), null);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("orders.not_found", (await JsonAsync(response)).GetProperty("errorCode").GetString());
    }

    [Fact]
    public async Task Checkout_CustomerWithoutACompany_Is403()
    {
        var customer = await CreateCustomerAsync(factory, withCompany: false);

        var response = await ClientFor(factory, customer).PostAsync(Checkout("ORD-1103"), null);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("orders.customer_profile_missing", (await JsonAsync(response)).GetProperty("errorCode").GetString());
    }

    [Fact]
    public async Task Checkout_WithoutPayHereSettings_Is503()
    {
        var customer = await CreateCustomerAsync(factory);
        var number = await AcceptedOrderAsync(factory, customer);
        await using var unconfigured = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Payments:PayHere:MerchantId", "");
            builder.UseSetting("Payments:PayHere:MerchantSecret", "");
        });
        var client = unconfigured.CreateClient();
        client.DefaultRequestHeaders.Authorization = ClientFor(factory, customer).DefaultRequestHeaders.Authorization;

        var response = await client.PostAsync(Checkout(number), null);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("payments.gateway_unavailable", (await JsonAsync(response)).GetProperty("errorCode").GetString());
    }

    [Fact]
    public async Task CustomerEndpoints_NeedACustomer()
    {
        var anonymous = factory.CreateClient();
        var coordinator = OrdersTestHelpers.ClientFor(factory, FleetSyncRoles.Coordinator);

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsync(Checkout("ORD-1103"), null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/customer/payments")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await coordinator.PostAsync(Checkout("ORD-1103"), null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await coordinator.GetAsync("/api/customer/payments")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await coordinator.GetAsync("/api/customer/payments/PAY-2026-000001")).StatusCode);
    }

    // ───────────── Notify ─────────────

    [Fact]
    public async Task Notify_Success_MarksThePaymentSucceeded_AndTheOrderPaid()
    {
        var customer = await CreateCustomerAsync(factory);
        var number = await AcceptedOrderAsync(factory, customer);
        var client = ClientFor(factory, customer);
        var payment = await StartCheckoutAsync(client, number);

        var response = await factory.CreateClient().PostAsync(NotifyRoute, NotifyForm(payment));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var status = await JsonAsync(await client.GetAsync($"/api/customer/payments/{payment}"));
        Assert.Equal("succeeded", status.GetProperty("status").GetString());
        Assert.Equal("VISA", status.GetProperty("method").GetString());
        Assert.Equal("1292", status.GetProperty("cardLast4").GetString());
        Assert.Equal(JsonValueKind.String, status.GetProperty("completedAt").ValueKind);

        var order = await OrderAsync(client, number);
        Assert.Equal("paid", order.GetProperty("paymentStatus").GetString());
        Assert.Single(order.GetProperty("history").EnumerateArray(), e => e.GetProperty("type").GetString() == "payment-received");

        var (recorded, outcome) = await QueryAsync(factory, async db =>
        {
            var row = await db.Payments.SingleAsync(p => p.PaymentNumber == payment);
            var note = await db.Notifications.Where(n => n.PaymentId == row.Id).SingleAsync();
            return (row.OrderRecorded, note.Outcome);
        });
        Assert.True(recorded);
        Assert.Equal(NotificationOutcome.Applied, outcome);
    }

    [Fact]
    public async Task Notify_Failed_MarksThePaymentFailed_AndTheOrderPaymentFailed_SoTheCustomerCanRetry()
    {
        var customer = await CreateCustomerAsync(factory);
        var number = await AcceptedOrderAsync(factory, customer);
        var client = ClientFor(factory, customer);
        var payment = await StartCheckoutAsync(client, number);

        var response = await factory.CreateClient().PostAsync(NotifyRoute, NotifyForm(payment, statusCode: "-2", statusMessage: "Insufficient funds"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var status = await JsonAsync(await client.GetAsync($"/api/customer/payments/{payment}"));
        Assert.Equal("failed", status.GetProperty("status").GetString());
        Assert.Equal("Insufficient funds", status.GetProperty("failureReason").GetString());
        Assert.Equal("payment-failed", (await OrderAsync(client, number)).GetProperty("paymentStatus").GetString());

        var retry = await client.PostAsync(Checkout(number), null);
        Assert.Equal(HttpStatusCode.Created, retry.StatusCode);
        Assert.NotEqual(payment, (await JsonAsync(retry)).GetProperty("paymentNumber").GetString());
    }

    [Fact]
    public async Task Notify_Duplicate_IsRecorded_AndChangesNothing()
    {
        var customer = await CreateCustomerAsync(factory);
        var number = await AcceptedOrderAsync(factory, customer);
        var client = ClientFor(factory, customer);
        var payment = await StartCheckoutAsync(client, number);
        var paymentId = Random.Shared.NextInt64(1, 9_999_999_999).ToString();
        var payHere = factory.CreateClient();

        var first = await payHere.PostAsync(NotifyRoute, NotifyForm(payment, paymentId: paymentId));
        var again = await payHere.PostAsync(NotifyRoute, NotifyForm(payment, paymentId: paymentId));
        // A late failure for a paid attempt is ignored (forward-only).
        var late = await payHere.PostAsync(NotifyRoute, NotifyForm(payment, statusCode: "-2", paymentId: paymentId));

        Assert.All(new[] { first, again, late }, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        var order = await OrderAsync(client, number);
        Assert.Equal("paid", order.GetProperty("paymentStatus").GetString());
        Assert.Single(order.GetProperty("history").EnumerateArray(), e => e.GetProperty("type").GetString() == "payment-received");
        var outcomes = await QueryAsync(factory, db => db.Notifications
            .Where(n => n.PayHereOrderId == payment).OrderBy(n => n.ReceivedAt).Select(n => n.Outcome).ToListAsync());
        Assert.Equal([NotificationOutcome.Applied, NotificationOutcome.Duplicate, NotificationOutcome.Ignored], outcomes);
        Assert.Equal("succeeded", (await JsonAsync(await client.GetAsync($"/api/customer/payments/{payment}"))).GetProperty("status").GetString());
    }

    [Fact]
    public async Task Notify_WrongSignature_Is200_RecordedAsRejected_AndChangesNothing()
    {
        var customer = await CreateCustomerAsync(factory);
        var number = await AcceptedOrderAsync(factory, customer);
        var client = ClientFor(factory, customer);
        var payment = await StartCheckoutAsync(client, number);
        var forged = Modules.Payments.Infrastructure.PayHere.PayHereSignature.NotifySignature(
            MerchantId, payment, "27660.00", "LKR", "2", "a-guessed-secret");

        var response = await factory.CreateClient().PostAsync(NotifyRoute, NotifyForm(payment, md5sig: forged));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("pending", (await JsonAsync(await client.GetAsync($"/api/customer/payments/{payment}"))).GetProperty("status").GetString());
        Assert.Equal("awaiting-payment", (await OrderAsync(client, number)).GetProperty("paymentStatus").GetString());
        var note = await QueryAsync(factory, db => db.Notifications.SingleAsync(n => n.PayHereOrderId == payment));
        Assert.False(note.SignatureValid);
        Assert.Equal((NotificationOutcome.Rejected, NotifyRules.BadSignature), (note.Outcome, note.Reason));
    }

    [Fact]
    public async Task Notify_WrongAmount_IsRejected_EvenWhenSigned()
    {
        var customer = await CreateCustomerAsync(factory);
        var number = await AcceptedOrderAsync(factory, customer);
        var client = ClientFor(factory, customer);
        var payment = await StartCheckoutAsync(client, number);

        var response = await factory.CreateClient().PostAsync(NotifyRoute, NotifyForm(payment, amount: "1.00"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("pending", (await JsonAsync(await client.GetAsync($"/api/customer/payments/{payment}"))).GetProperty("status").GetString());
        Assert.Equal("awaiting-payment", (await OrderAsync(client, number)).GetProperty("paymentStatus").GetString());
        var note = await QueryAsync(factory, db => db.Notifications.SingleAsync(n => n.PayHereOrderId == payment));
        Assert.True(note.SignatureValid);
        Assert.Equal((NotificationOutcome.Rejected, NotifyRules.AmountMismatch), (note.Outcome, note.Reason));
    }

    [Fact]
    public async Task Notify_UnknownOrderId_IsRecordedAsRejected()
    {
        var unknown = $"PAY-2026-9{Random.Shared.Next(10_000_000, 99_999_999)}";

        var response = await factory.CreateClient().PostAsync(NotifyRoute, NotifyForm(unknown));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var note = await QueryAsync(factory, db => db.Notifications.SingleAsync(n => n.PayHereOrderId == unknown));
        Assert.Null(note.PaymentId);
        Assert.Equal((NotificationOutcome.Rejected, NotifyRules.UnknownPayment), (note.Outcome, note.Reason));
    }

    [Fact]
    public async Task Notify_SuccessForAnOrderThatCanNoLongerBePaid_KeepsThePayment_WithOrderRecordedFalse()
    {
        var customer = await CreateCustomerAsync(factory);
        var number = await AcceptedOrderAsync(factory, customer);
        var client = ClientFor(factory, customer);
        var first = await StartCheckoutAsync(client, number);
        // A second attempt after the first expired (customer opened PayHere twice); both later succeed.
        await QueryAsync(factory, db => db.Database.ExecuteSqlInterpolatedAsync(
            $"""UPDATE payments."Payments" SET "CreatedAt" = now() - interval '1 hour' WHERE "PaymentNumber" = {first}"""));
        var second = await StartCheckoutAsync(client, number);
        var payHere = factory.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await payHere.PostAsync(NotifyRoute, NotifyForm(second))).StatusCode);
        var late = await payHere.PostAsync(NotifyRoute, NotifyForm(first));

        Assert.Equal(HttpStatusCode.OK, late.StatusCode);
        var row = await QueryAsync(factory, db => db.Payments.SingleAsync(p => p.PaymentNumber == first));
        // The money was taken, so the attempt says so; the order was already paid by the other attempt.
        Assert.Equal(PaymentStatus.Succeeded, row.Status);
        Assert.False(row.OrderRecorded);
        var order = await OrderAsync(client, number);
        Assert.Single(order.GetProperty("history").EnumerateArray(), e => e.GetProperty("type").GetString() == "payment-received");
        var note = await QueryAsync(factory, db => db.Notifications.SingleAsync(n => n.PayHereOrderId == first));
        Assert.StartsWith("Order not recorded", note.Reason);
    }

    [Theory]
    [InlineData("md5sig")]
    [InlineData("order_id")]
    [InlineData("status_code")]
    public async Task Notify_MissingASignedField_Is400(string missing)
    {
        var fields = new Dictionary<string, string>
        {
            ["merchant_id"] = MerchantId,
            ["order_id"] = "PAY-2026-000001",
            ["payhere_amount"] = "27660.00",
            ["payhere_currency"] = "LKR",
            ["status_code"] = "2",
            ["md5sig"] = new string('A', 32),
        };
        fields.Remove(missing);

        var response = await factory.CreateClient().PostAsync(NotifyRoute, new FormUrlEncodedContent(fields));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Notify_NotAForm_Is400()
    {
        var response = await factory.CreateClient().PostAsync(NotifyRoute, new StringContent("{}", System.Text.Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // ───────────── Status ─────────────

    [Fact]
    public async Task Status_AnotherCompanysPayment_Is404()
    {
        var owner = await CreateCustomerAsync(factory);
        var payment = await StartCheckoutAsync(ClientFor(factory, owner), await AcceptedOrderAsync(factory, owner));
        var colleague = await CreateCustomerAsync(factory, sameCompanyAs: owner);
        var stranger = await CreateCustomerAsync(factory);

        var seenByColleague = await ClientFor(factory, colleague).GetAsync($"/api/customer/payments/{payment}");
        var seenByStranger = await ClientFor(factory, stranger).GetAsync($"/api/customer/payments/{payment}");

        Assert.Equal(HttpStatusCode.OK, seenByColleague.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, seenByStranger.StatusCode);
        Assert.Equal("payments.not_found", (await JsonAsync(seenByStranger)).GetProperty("errorCode").GetString());
    }

    [Fact]
    public async Task Status_UnknownPaymentNumber_Is404()
    {
        var customer = await CreateCustomerAsync(factory);

        var response = await ClientFor(factory, customer).GetAsync("/api/customer/payments/PAY-2026-999999");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("payments.not_found", (await JsonAsync(response)).GetProperty("errorCode").GetString());
    }

    [Fact]
    public async Task Status_WithoutAToken_Is401()
    {
        var owner = await CreateCustomerAsync(factory);
        var payment = await StartCheckoutAsync(ClientFor(factory, owner), await AcceptedOrderAsync(factory, owner));

        var response = await factory.CreateClient().GetAsync($"/api/customer/payments/{payment}");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // ───────────── History ─────────────

    [Fact]
    public async Task History_CustomerWithoutACompany_Is403()
    {
        var customer = await CreateCustomerAsync(factory, withCompany: false);

        var response = await ClientFor(factory, customer).GetAsync("/api/customer/payments");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("orders.customer_profile_missing", (await JsonAsync(response)).GetProperty("errorCode").GetString());
    }

    [Fact]
    public async Task History_ListsPaidAndFailed_NotPending_WithKpis_AndFilters()
    {
        var customer = await CreateCustomerAsync(factory);
        var client = ClientFor(factory, customer);
        var payHere = factory.CreateClient();

        var paidOrder = await AcceptedOrderAsync(factory, customer);
        var paid = await StartCheckoutAsync(client, paidOrder);
        await payHere.PostAsync(NotifyRoute, NotifyForm(paid));

        var failedOrder = await AcceptedOrderAsync(factory, customer);
        var failed = await StartCheckoutAsync(client, failedOrder);
        await payHere.PostAsync(NotifyRoute, NotifyForm(failed, statusCode: "-2"));

        var pendingOrder = await AcceptedOrderAsync(factory, customer);
        await StartCheckoutAsync(client, pendingOrder);

        var all = await JsonAsync(await client.GetAsync("/api/customer/payments"));
        var onlyPaid = await JsonAsync(await client.GetAsync("/api/customer/payments?status=paid"));

        Assert.Equal(2, all.GetProperty("totalCount").GetInt32());
        Assert.Equal(
            new[] { failed, paid }.Order(),
            all.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("paymentNumber").GetString()!).Order());
        var paidRow = all.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("paymentNumber").GetString() == paid);
        Assert.Equal("paid", paidRow.GetProperty("status").GetString());
        Assert.Equal("Nugegoda", paidRow.GetProperty("pickupCity").GetString());

        Assert.Equal(paid, onlyPaid.GetProperty("items").EnumerateArray().Single().GetProperty("paymentNumber").GetString());

        var kpis = all.GetProperty("kpis");
        Assert.Equal(QuotedTotal, kpis.GetProperty("paidThisMonth").GetProperty("amount").GetDecimal());
        Assert.Equal(1, kpis.GetProperty("paidThisMonth").GetProperty("count").GetInt32());
        Assert.Equal(paidOrder, kpis.GetProperty("lastPayment").GetProperty("orderNumber").GetString());
        Assert.Equal(1, kpis.GetProperty("failedThisMonth").GetInt32());
        Assert.Equal(1, kpis.GetProperty("paidThisYear").GetProperty("orderCount").GetInt32());
        // Filters don't change the KPIs.
        Assert.Equal(1, onlyPaid.GetProperty("kpis").GetProperty("failedThisMonth").GetInt32());
    }

    [Fact]
    public async Task History_OnlyShowsTheCallersCompany()
    {
        var owner = await CreateCustomerAsync(factory);
        var payment = await StartCheckoutAsync(ClientFor(factory, owner), await AcceptedOrderAsync(factory, owner));
        await factory.CreateClient().PostAsync(NotifyRoute, NotifyForm(payment));
        var stranger = await CreateCustomerAsync(factory);

        var body = await JsonAsync(await ClientFor(factory, stranger).GetAsync("/api/customer/payments"));

        Assert.Equal(0, body.GetProperty("totalCount").GetInt32());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("kpis").GetProperty("lastPayment").ValueKind);
    }

    [Fact]
    public async Task History_InvalidQuery_Is400()
    {
        var customer = await CreateCustomerAsync(factory);

        var response = await ClientFor(factory, customer).GetAsync("/api/customer/payments?pageSize=500");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("validation_failed", (await JsonAsync(response)).GetProperty("errorCode").GetString());
    }
}
