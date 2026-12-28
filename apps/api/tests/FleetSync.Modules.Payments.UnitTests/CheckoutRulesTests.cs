using FleetSync.Modules.Orders.Contracts;
using FleetSync.Modules.Payments.Application.Checkout;
using FleetSync.Modules.Payments.Application.Common;
using FleetSync.Modules.Payments.Domain;
using FleetSync.Modules.Payments.Infrastructure.PayHere;
using FleetSync.Modules.Payments.Infrastructure.Persistence;

namespace FleetSync.Modules.Payments.UnitTests;

/// <summary>The payable rule (incl. DI-47), attempt reuse and the signed PayHere payload (plan §4.1, §5.1, §5.3).</summary>
public class CheckoutRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 4, 11, 0, TimeSpan.Zero);

    private static readonly PayableOrder Payable = new(
        Guid.CreateVersion7(), "ORD-1103", "accepted", "awaiting-payment", IsPaid: false, IsPayable: true,
        Amount: 3750m, "LKR", "QT-2026-0042", Now.AddDays(7),
        "No. 215, Nawala Road", "Nugegoda", "Kurunegala", "077 214 5590");

    [Fact]
    public void An_accepted_order_awaiting_payment_with_a_valid_quotation_is_payable()
    {
        Assert.Null(CheckoutRules.Check(Payable, Now));
        Assert.Null(CheckoutRules.Check(Payable with { PaymentStatus = "payment-failed" }, Now));
    }

    [Fact]
    public void A_paid_order_is_already_paid()
    {
        var error = CheckoutRules.Check(Payable with { PaymentStatus = "paid", IsPaid = true, IsPayable = false }, Now);

        Assert.Equal(("payments.already_paid", 409), (error?.Code, error?.StatusCode));
    }

    [Theory]
    [InlineData("pending-review", "not-due")]
    [InlineData("quoted", "awaiting-payment")]
    [InlineData("declined", "no-payment")]
    [InlineData("cancelled", "no-payment")]
    public void An_order_without_an_accepted_quotation_is_not_payable(string orderStatus, string paymentStatus)
    {
        var error = CheckoutRules.Check(
            Payable with { OrderStatus = orderStatus, PaymentStatus = paymentStatus, IsPayable = false }, Now);

        Assert.Equal("payments.not_payable", error?.Code);
        Assert.Equal(orderStatus, error?.Extensions?["orderStatus"]);
    }

    [Fact]
    public void An_accepted_quotation_past_its_validity_is_expired_DI47()
    {
        Assert.Equal("payments.quotation_expired", CheckoutRules.Check(Payable with { QuotationValidUntil = Now }, Now)?.Code);
        Assert.Null(CheckoutRules.Check(Payable with { QuotationValidUntil = Now.AddSeconds(1) }, Now));
    }

    [Fact]
    public void A_pending_attempt_is_reused_only_within_the_timeout()
    {
        var timeout = TimeSpan.FromMinutes(15);

        Assert.True(CheckoutRules.IsReusable(PaymentRulesTests.NewPayment(Now.AddMinutes(-14)), Now, timeout));
        Assert.False(CheckoutRules.IsReusable(PaymentRulesTests.NewPayment(Now.AddMinutes(-15)), Now, timeout));

        var failed = PaymentRulesTests.NewPayment(Now.AddMinutes(-1));
        failed.ApplyResult(PaymentStatus.Failed, -2, null, null, null, null, Now);
        Assert.False(CheckoutRules.IsReusable(failed, Now, timeout));
    }

    [Theory]
    [InlineData("Dilini Perera", "Dilini", "Perera")]
    [InlineData("  Kasun  Jayasinghe Silva ", "Kasun", "Jayasinghe Silva")]
    [InlineData("Nimal", "Nimal", "Nimal")]
    [InlineData("", "Customer", "Customer")]
    public void PayHere_gets_a_first_and_a_last_name(string full, string first, string last)
    {
        Assert.Equal((first, last), CheckoutRules.SplitName(full));
    }

    [Theory]
    [InlineData("077 214 5590", "0772145590")]
    [InlineData("+94 77-214-5590", "+94772145590")]
    [InlineData(null, "")]
    public void Phone_numbers_lose_spaces_and_dashes(string? phone, string expected)
    {
        Assert.Equal(expected, CheckoutRules.Phone(phone));
    }

    [Fact]
    public void Payment_numbers_have_the_year_and_six_digits()
    {
        Assert.Equal("PAY-2026-000123", PaymentNumbers.Format(2026, 123));
        Assert.Equal("PAY-2027-1234567", PaymentNumbers.Format(2027, 1_234_567));
    }

    [Fact]
    public void The_payload_is_signed_with_the_hashed_amount_text_and_has_every_field_PayHere_requires()
    {
        var payHere = new PayHereOptions
        {
            MerchantId = "1211149",
            MerchantSecret = "TestSecret-NotReal-1234567890",
            NotifyUrl = "https://abc.ngrok-free.app/api/payments/payhere/notify",
        };
        var attempt = PaymentRulesTests.NewPayment(Now);
        var customer = new PayingCustomer(Guid.CreateVersion7(), Guid.CreateVersion7(), "Dilini Perera", "orders@lankatiles.lk", null);

        var payload = CheckoutRules.Payload(attempt, customer, Payable, payHere);

        Assert.True(payload.Sandbox);
        Assert.Equal(("1211149", "PAY-2026-000123", "3750.00", "LKR"), (payload.MerchantId, payload.OrderId, payload.Amount, payload.Currency));
        // Same inputs as PayHereSignatureTests.CheckoutHash_matches_the_documented_formula.
        Assert.Equal("7FE19B3051A143042847B1E8D9BC5C97", payload.Hash);
        Assert.Equal("http://localhost:5173/customer/payments/PAY-2026-000123", payload.ReturnUrl);
        Assert.Equal("http://localhost:5173/customer/quotations/ORD-1103/pay", payload.CancelUrl);
        Assert.Equal(payHere.NotifyUrl, payload.NotifyUrl);
        Assert.Equal(("Dilini", "Perera", "orders@lankatiles.lk"), (payload.FirstName, payload.LastName, payload.Email));
        // No phone on the account: the order's contact phone.
        Assert.Equal("0772145590", payload.Phone);
        Assert.Equal(("No. 215, Nawala Road", "Nugegoda", "Sri Lanka"), (payload.Address, payload.City, payload.Country));
        Assert.Equal("Transport order ORD-1103", payload.Items);
        Assert.Equal("ORD-1103", payload.Custom1);
    }
}
