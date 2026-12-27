using System.Net;
using FleetSync.Application.Security;
using FleetSync.IntegrationTests.Auth;
using FleetSync.IntegrationTests.Orders;
using FleetSync.Modules.Payments.Application.Invoices;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static FleetSync.IntegrationTests.Orders.CustomerTestHelpers;
using static FleetSync.IntegrationTests.Payments.PaymentTestHelpers;

namespace FleetSync.IntegrationTests.Payments;

/// <summary>
/// Invoices against PostgreSQL (payments-module-plan.md, "As built (invoices)"): one invoice per paid order, issued by
/// the notify, never twice, backfilled when missing, shown on status, history and the dashboard, and downloadable as a
/// PDF by the paying company only.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class InvoicesApiTests(AuthApiFactory factory)
{
    private static string Pdf(string invoiceNumber) => $"/api/customer/invoices/{invoiceNumber}/pdf";

    [Fact]
    public async Task A_successful_notify_issues_one_invoice_shown_on_status_and_history()
    {
        var customer = await CreateCustomerAsync(factory);
        var (orderNumber, paymentNumber) = await PaidOrderAsync(customer);
        var client = ClientFor(factory, customer);

        var invoice = await QueryAsync(factory, db => db.Invoices.Include(i => i.Lines).SingleAsync(i => i.OrderNumber == orderNumber));
        Assert.Matches(@"^INV-\d{4}-\d{6,}$", invoice.InvoiceNumber);
        Assert.Equal(QuotedTotal, invoice.Total);
        Assert.Equal(QuotedTotal, invoice.Lines.Sum(l => l.Amount));
        Assert.Equal(customer.CompanyName, invoice.BilledCompanyName);
        Assert.Equal(paymentNumber, invoice.PaymentNumber);

        var status = await JsonAsync(await client.GetAsync($"/api/customer/payments/{paymentNumber}"));
        Assert.Equal(invoice.InvoiceNumber, status.GetProperty("invoiceNumber").GetString());

        var history = await JsonAsync(await client.GetAsync("/api/customer/payments"));
        var row = history.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("paymentNumber").GetString() == paymentNumber);
        Assert.Equal(invoice.InvoiceNumber, row.GetProperty("invoiceNumber").GetString());
    }

    [Fact]
    public async Task A_repeated_notify_and_the_backfill_never_issue_a_second_invoice()
    {
        var customer = await CreateCustomerAsync(factory);
        var payHerePaymentId = Random.Shared.NextInt64(320_000_000_000, 329_999_999_999).ToString();
        var (orderNumber, paymentNumber) = await PaidOrderAsync(customer, payHerePaymentId);

        var again = await factory.CreateClient().PostAsync(NotifyRoute, NotifyForm(paymentNumber, paymentId: payHerePaymentId));
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        await BackfillAsync();
        await BackfillAsync();

        Assert.Equal(1, await QueryAsync(factory, db => db.Invoices.CountAsync(i => i.OrderNumber == orderNumber)));
    }

    [Fact]
    public async Task The_backfill_issues_a_missing_invoice_once()
    {
        var customer = await CreateCustomerAsync(factory);
        var (orderNumber, _) = await PaidOrderAsync(customer);
        // As if the payment succeeded before invoices existed.
        await QueryAsync(factory, db => db.Invoices.Where(i => i.OrderNumber == orderNumber).ExecuteDeleteAsync());

        await BackfillAsync();
        await BackfillAsync();

        var invoices = await QueryAsync(factory, db => db.Invoices.Where(i => i.OrderNumber == orderNumber).ToListAsync());
        var invoice = Assert.Single(invoices);
        var payment = await QueryAsync(factory, db => db.Payments.SingleAsync(p => p.OrderNumber == orderNumber));
        Assert.Equal(payment.CompletedAt, invoice.IssuedAt);
    }

    [Fact]
    public async Task A_failed_payment_gets_no_invoice()
    {
        var customer = await CreateCustomerAsync(factory);
        var orderNumber = await AcceptedOrderAsync(factory, customer);
        var paymentNumber = await StartCheckoutAsync(ClientFor(factory, customer), orderNumber);

        await factory.CreateClient().PostAsync(NotifyRoute, NotifyForm(paymentNumber, statusCode: "-2"));
        await BackfillAsync();

        Assert.False(await QueryAsync(factory, db => db.Invoices.AnyAsync(i => i.OrderNumber == orderNumber)));
        var status = await JsonAsync(await ClientFor(factory, customer).GetAsync($"/api/customer/payments/{paymentNumber}"));
        Assert.Equal(System.Text.Json.JsonValueKind.Null, status.GetProperty("invoiceNumber").ValueKind);
    }

    [Fact]
    public async Task The_dashboard_shows_the_invoice_number_on_recent_payments()
    {
        var customer = await CreateCustomerAsync(factory);
        var (orderNumber, _) = await PaidOrderAsync(customer);
        var invoiceNumber = await InvoiceNumberAsync(orderNumber);

        var dashboard = await JsonAsync(await ClientFor(factory, customer).GetAsync("/api/customer/dashboard"));

        var row = dashboard.GetProperty("recentPayments").EnumerateArray().Single(r => r.GetProperty("orderNumber").GetString() == orderNumber);
        Assert.Equal(invoiceNumber, row.GetProperty("invoiceId").GetString());
    }

    // ───────────── PDF download ─────────────

    [Fact]
    public async Task The_paying_company_downloads_the_pdf()
    {
        var customer = await CreateCustomerAsync(factory);
        var (orderNumber, _) = await PaidOrderAsync(customer);
        var invoiceNumber = await InvoiceNumberAsync(orderNumber);

        var response = await ClientFor(factory, customer).GetAsync(Pdf(invoiceNumber.ToLowerInvariant()));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/pdf", response.Content.Headers.ContentType?.MediaType);
        var disposition = response.Content.Headers.ContentDisposition;
        Assert.Equal($"Invoice_{invoiceNumber}.pdf", disposition?.FileNameStar ?? disposition?.FileName?.Trim('"'));
        var bytes = await response.Content.ReadAsByteArrayAsync();
        Assert.Equal("%PDF"u8.ToArray(), bytes[..4]);
    }

    [Fact]
    public async Task A_colleague_in_the_same_company_downloads_it_too()
    {
        var payer = await CreateCustomerAsync(factory);
        var colleague = await CreateCustomerAsync(factory, sameCompanyAs: payer);
        var (orderNumber, _) = await PaidOrderAsync(payer);

        var response = await ClientFor(factory, colleague).GetAsync(Pdf(await InvoiceNumberAsync(orderNumber)));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Another_companys_invoice_is_not_found()
    {
        var payer = await CreateCustomerAsync(factory);
        var stranger = await CreateCustomerAsync(factory);
        var (orderNumber, _) = await PaidOrderAsync(payer);

        var response = await ClientFor(factory, stranger).GetAsync(Pdf(await InvoiceNumberAsync(orderNumber)));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("payments.invoice_not_found", (await JsonAsync(response)).GetProperty("errorCode").GetString());
    }

    [Fact]
    public async Task An_unknown_invoice_is_not_found()
    {
        var customer = await CreateCustomerAsync(factory);

        var response = await ClientFor(factory, customer).GetAsync(Pdf("INV-1999-000001"));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task A_customer_without_a_company_is_403()
    {
        var customer = await CreateCustomerAsync(factory, withCompany: false);

        var response = await ClientFor(factory, customer).GetAsync(Pdf("INV-2026-000001"));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("orders.customer_profile_missing", (await JsonAsync(response)).GetProperty("errorCode").GetString());
    }

    [Fact]
    public async Task Only_customers_may_download_invoices()
    {
        var anonymous = factory.CreateClient();
        var coordinator = OrdersTestHelpers.ClientFor(factory, FleetSyncRoles.Coordinator);

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(Pdf("INV-2026-000001"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await coordinator.GetAsync(Pdf("INV-2026-000001"))).StatusCode);
    }

    // ───────────── Helpers ─────────────

    /// <summary>An accepted order paid through checkout and a successful notify; returns the order and payment numbers.</summary>
    private async Task<(string OrderNumber, string PaymentNumber)> PaidOrderAsync(TestCustomer customer, string? payHerePaymentId = null)
    {
        var orderNumber = await AcceptedOrderAsync(factory, customer);
        var paymentNumber = await StartCheckoutAsync(ClientFor(factory, customer), orderNumber);
        var notify = await factory.CreateClient().PostAsync(NotifyRoute, NotifyForm(paymentNumber, paymentId: payHerePaymentId));
        Assert.Equal(HttpStatusCode.OK, notify.StatusCode);
        return (orderNumber, paymentNumber);
    }

    private Task<string> InvoiceNumberAsync(string orderNumber) =>
        QueryAsync(factory, db => db.Invoices.Where(i => i.OrderNumber == orderNumber).Select(i => i.InvoiceNumber).SingleAsync());

    private async Task BackfillAsync()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<InvoiceIssuer>().IssueMissingAsync(CancellationToken.None);
    }
}
