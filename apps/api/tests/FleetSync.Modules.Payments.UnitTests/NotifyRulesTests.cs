using FleetSync.Modules.Payments.Application.CustomerPayments;
using FleetSync.Modules.Payments.Application.Notify;
using FleetSync.Modules.Payments.Domain;
using FleetSync.Modules.Payments.Infrastructure.PayHere;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;

namespace FleetSync.Modules.Payments.UnitTests;

/// <summary>Reading the notify form and the checks before anything is applied (plan §5.2), plus history and status views.</summary>
public class NotifyRulesTests
{
    private const string Secret = "TestSecret-NotReal-1234567890";

    private static readonly PayHereOptions PayHere = new() { MerchantId = "1211149", MerchantSecret = Secret };

    private static NotifyForm Signed(string amount = "3750.00", string status = "2", string currency = "LKR", string merchant = "1211149") =>
        new(merchant, "PAY-2026-000123", "320025071278", amount, currency, status,
            PayHereSignature.NotifySignature(merchant, "PAY-2026-000123", amount, currency, status, Secret),
            "VISA", "Successfully completed", "************1292");

    [Fact]
    public void A_form_with_every_signed_field_is_read_and_the_card_holder_name_is_not()
    {
        var form = new FormCollection(new Dictionary<string, StringValues>
        {
            ["merchant_id"] = "1211149",
            ["order_id"] = "PAY-2026-000123",
            ["payment_id"] = "320025071278",
            ["payhere_amount"] = "3750.00",
            ["payhere_currency"] = "LKR",
            ["status_code"] = "2",
            ["md5sig"] = "CBC1009F02DD5027F4027078E029AA8E",
            ["card_holder_name"] = "D PERERA",
            ["card_no"] = "************1292",
            ["card_expiry"] = "12/28",
        });

        var fields = NotifyForm.From(form);

        Assert.NotNull(fields);
        Assert.Equal(("PAY-2026-000123", "3750.00", "2"), (fields.OrderId, fields.Amount, fields.StatusCode));
        Assert.DoesNotContain("PERERA", fields.ToString());
        Assert.DoesNotContain("12/28", fields.ToString());
    }

    [Theory]
    [InlineData("merchant_id")]
    [InlineData("order_id")]
    [InlineData("payhere_amount")]
    [InlineData("payhere_currency")]
    [InlineData("status_code")]
    [InlineData("md5sig")]
    public void A_form_missing_a_signed_field_is_not_parsed(string missing)
    {
        var values = new Dictionary<string, StringValues>
        {
            ["merchant_id"] = "1211149",
            ["order_id"] = "PAY-2026-000123",
            ["payhere_amount"] = "3750.00",
            ["payhere_currency"] = "LKR",
            ["status_code"] = "2",
            ["md5sig"] = "CBC1009F02DD5027F4027078E029AA8E",
        };
        values.Remove(missing);

        Assert.Null(NotifyForm.From(new FormCollection(values)));
    }

    [Fact]
    public void A_correctly_signed_notify_from_our_merchant_passes()
    {
        Assert.Null(NotifyRules.CheckSignature(Signed(), PayHere));
    }

    [Fact]
    public void A_wrong_signature_is_refused()
    {
        Assert.Equal(NotifyRules.BadSignature, NotifyRules.CheckSignature(Signed() with { Md5Sig = new string('A', 32) }, PayHere));
        // A valid signature for another status can't be replayed as a success.
        Assert.Equal(NotifyRules.BadSignature, NotifyRules.CheckSignature(Signed(status: "-2") with { StatusCode = "2" }, PayHere));
    }

    [Fact]
    public void Another_merchant_is_refused_even_when_signed_with_our_secret()
    {
        Assert.Equal(NotifyRules.UnknownMerchant, NotifyRules.CheckSignature(Signed(merchant: "1211150"), PayHere));
    }

    [Fact]
    public void Without_PayHere_settings_nothing_can_be_verified()
    {
        Assert.Equal(NotifyRules.NotConfigured, NotifyRules.CheckSignature(Signed(), new PayHereOptions()));
    }

    [Theory]
    [InlineData("3750.00", "LKR", true)]
    [InlineData("3750", "LKR", true)]
    [InlineData("3750.01", "LKR", false)]
    [InlineData("1.00", "LKR", false)]
    [InlineData("3,750.00", "LKR", false)]
    [InlineData("3750.00", "USD", false)]
    public void The_amount_and_currency_must_be_the_attempts(string amount, string currency, bool matches)
    {
        var attempt = PaymentRulesTests.NewPayment();

        Assert.Equal(matches ? null : NotifyRules.AmountMismatch, NotifyRules.CheckAmount(Signed(amount, currency: currency), attempt));
    }

    [Fact]
    public void Status_codes_are_read_from_the_form()
    {
        Assert.Equal((-2, PaymentStatus.Failed), NotifyRules.Status(Signed(status: "-2")));
        Assert.Null(NotifyRules.Status(Signed(status: "7")));
        Assert.Null(NotifyRules.Status(Signed(status: "two")));
    }

    [Fact]
    public void Failure_reasons_for_the_result_page()
    {
        Assert.Equal("Insufficient funds", PaymentViews.FailureReason(PaymentStatus.Failed, "Insufficient funds"));
        Assert.Equal("You cancelled the payment.", PaymentViews.FailureReason(PaymentStatus.Cancelled, "Canceled"));
        Assert.Null(PaymentViews.FailureReason(PaymentStatus.Succeeded, "Successfully completed"));
    }
}
