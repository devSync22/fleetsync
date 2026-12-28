using FleetSync.Modules.Payments.Domain;

namespace FleetSync.Modules.Payments.UnitTests;

/// <summary>Status-code mapping, forward-only transitions and card digits (payments-module-plan.md §3, §5.2).</summary>
public class PaymentRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 4, 11, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(2, "Succeeded")]
    [InlineData(0, "Pending")]
    [InlineData(-1, "Cancelled")]
    [InlineData(-2, "Failed")]
    [InlineData(-3, "ChargedBack")]
    public void PayHere_status_codes_map_to_our_statuses(int code, string expected)
    {
        Assert.Equal(S(expected), PaymentRules.FromStatusCode(code));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(-4)]
    public void Undocumented_status_codes_map_to_nothing(int code)
    {
        Assert.Null(PaymentRules.FromStatusCode(code));
    }

    [Theory]
    [InlineData("Pending", "Succeeded")]
    [InlineData("Pending", "Failed")]
    [InlineData("Pending", "Cancelled")]
    [InlineData("Pending", "Expired")]
    [InlineData("Expired", "Succeeded")]
    [InlineData("Succeeded", "ChargedBack")]
    [InlineData("Succeeded", "Refunded")]
    public void Forward_moves_are_applied(string current, string incoming)
    {
        Assert.Equal(TransitionDecision.Apply, PaymentRules.Decide(S(current), S(incoming)));
    }

    [Theory]
    [InlineData("Succeeded", "Failed")]
    [InlineData("Succeeded", "Pending")]
    [InlineData("Failed", "Succeeded")]
    [InlineData("Cancelled", "Succeeded")]
    [InlineData("Expired", "Failed")]
    [InlineData("ChargedBack", "Succeeded")]
    public void Backward_or_sideways_moves_are_ignored(string current, string incoming)
    {
        Assert.Equal(TransitionDecision.Ignore, PaymentRules.Decide(S(current), S(incoming)));
    }

    [Theory]
    [InlineData("Pending")]
    [InlineData("Succeeded")]
    [InlineData("Failed")]
    public void The_same_status_again_is_a_duplicate(string status)
    {
        Assert.Equal(TransitionDecision.Duplicate, PaymentRules.Decide(S(status), S(status)));
    }

    [Theory]
    [InlineData("************4564", "4564")]
    [InlineData("491621******1292", "1292")]
    [InlineData(" 4564 ", "4564")]
    [InlineData("****", null)]
    [InlineData("12", null)]
    [InlineData(null, null)]
    public void Only_the_last_four_digits_of_the_card_are_kept(string? masked, string? expected)
    {
        Assert.Equal(expected, PaymentRules.CardLast4(masked));
    }

    [Fact]
    public void A_success_completes_the_attempt_once_and_a_charge_back_keeps_that_time()
    {
        var payment = NewPayment();

        payment.ApplyResult(PaymentStatus.Succeeded, 2, "320025071278", "Successfully completed", "VISA", "1292", Now);
        payment.ApplyResult(PaymentStatus.ChargedBack, -3, "320025071278", null, null, null, Now.AddDays(10));

        Assert.Equal(PaymentStatus.ChargedBack, payment.Status);
        Assert.Equal(Now, payment.CompletedAt);
        Assert.Equal(("320025071278", "VISA", "1292"), (payment.PayHerePaymentId, payment.Method, payment.CardLast4));
    }

    [Fact]
    public void An_expired_attempt_can_still_succeed_late()
    {
        var payment = NewPayment();
        payment.Expire();

        payment.ApplyResult(PaymentStatus.Succeeded, 2, "320025071279", null, "MASTER", null, Now);

        Assert.Equal(PaymentStatus.Succeeded, payment.Status);
    }

    [Fact]
    public void A_backward_move_throws_in_the_domain()
    {
        var payment = NewPayment();
        payment.ApplyResult(PaymentStatus.Succeeded, 2, "320025071278", null, null, null, Now);

        Assert.Throws<InvalidOperationException>(
            () => payment.ApplyResult(PaymentStatus.Failed, -2, "320025071278", null, null, null, Now));
    }

    [Fact]
    public void Only_a_pending_attempt_can_expire()
    {
        var payment = NewPayment();
        payment.ApplyResult(PaymentStatus.Failed, -2, null, "Insufficient funds", null, null, Now);

        Assert.Throws<InvalidOperationException>(payment.Expire);
    }

    private static PaymentStatus S(string name) => Enum.Parse<PaymentStatus>(name);

    internal static Payment NewPayment(DateTimeOffset? createdAt = null) => Payment.Start(
        "PAY-2026-000123", Guid.CreateVersion7(), "ORD-1103", Guid.CreateVersion7(), Guid.CreateVersion7(),
        "Kurunegala", "Kurunegala", 3750m, "LKR", Now.AddDays(7), createdAt ?? Now.AddMinutes(-1));
}
