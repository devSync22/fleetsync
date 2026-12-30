using FleetSync.Modules.Payments.Domain;
using FleetSync.Modules.Payments.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FleetSync.Modules.Payments.UnitTests;

/// <summary>
/// A signed notify with over-long text fields still completes the payment, and every value fits its column, so the save
/// can't fail with a database error and lose a paid result. The model test proves the columns use the same lengths.
/// </summary>
public class PaymentFieldLengthsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 4, 11, 0, TimeSpan.Zero);

    [Fact]
    public void A_too_long_status_message_is_cut_to_the_column_and_the_payment_still_completes()
    {
        var payment = PaymentRulesTests.NewPayment();
        var longMessage = new string('x', 500);
        var longPaymentId = new string('9', 80);
        var longMethod = "VISA-" + new string('Z', 60);

        payment.ApplyResult(PaymentStatus.Succeeded, 2, longPaymentId, longMessage, longMethod, "1292", Now);

        Assert.Equal(PaymentStatus.Succeeded, payment.Status);
        Assert.Equal(Now, payment.CompletedAt);
        Assert.Equal(longMessage[..PaymentFieldLengths.StatusMessage], payment.StatusMessage);
        Assert.Equal(longPaymentId[..PaymentFieldLengths.PayHerePaymentId], payment.PayHerePaymentId);
        Assert.Equal(longMethod[..PaymentFieldLengths.Method], payment.Method);

        // Every saved value fits the column the model declares.
        var columns = PaymentColumns();
        Assert.True(payment.StatusMessage!.Length <= columns[nameof(Payment.StatusMessage)]);
        Assert.True(payment.PayHerePaymentId!.Length <= columns[nameof(Payment.PayHerePaymentId)]);
        Assert.True(payment.Method!.Length <= columns[nameof(Payment.Method)]);
    }

    [Fact]
    public void Short_values_are_kept_as_sent_and_a_missing_one_keeps_the_previous_value()
    {
        var payment = PaymentRulesTests.NewPayment();
        payment.ApplyResult(PaymentStatus.Succeeded, 2, "320025071278", "Successfully completed", "VISA", "1292", Now);
        payment.ApplyResult(PaymentStatus.ChargedBack, -3, null, null, null, null, Now.AddDays(10));

        Assert.Equal(("320025071278", "Successfully completed", "VISA"), (payment.PayHerePaymentId, payment.StatusMessage, payment.Method));
    }

    [Fact]
    public void Notification_values_are_cut_to_their_columns()
    {
        var notification = PaymentNotification.Record(
            null, new string('P', 90), new string('9', 90), new string('2', 40), new string('1', 60), new string('L', 40),
            signatureValid: true, NotificationOutcome.Applied, new string('r', 400), Now);

        Assert.Equal(PaymentFieldLengths.NotifiedId, notification.PayHereOrderId!.Length);
        Assert.Equal(PaymentFieldLengths.NotifiedId, notification.PayHerePaymentId!.Length);
        Assert.Equal(PaymentFieldLengths.NotifiedCode, notification.StatusCode!.Length);
        Assert.Equal(PaymentFieldLengths.NotifiedAmount, notification.Amount!.Length);
        Assert.Equal(PaymentFieldLengths.NotifiedCode, notification.Currency!.Length);
        Assert.Equal(PaymentFieldLengths.Reason, notification.Reason!.Length);
    }

    [Fact]
    public void The_model_uses_the_shared_lengths()
    {
        var payment = PaymentColumns();
        Assert.Equal(PaymentFieldLengths.PayHerePaymentId, payment[nameof(Payment.PayHerePaymentId)]);
        Assert.Equal(PaymentFieldLengths.StatusMessage, payment[nameof(Payment.StatusMessage)]);
        Assert.Equal(PaymentFieldLengths.Method, payment[nameof(Payment.Method)]);

        var notification = Columns<PaymentNotification>();
        Assert.Equal(PaymentFieldLengths.NotifiedId, notification[nameof(PaymentNotification.PayHereOrderId)]);
        Assert.Equal(PaymentFieldLengths.NotifiedId, notification[nameof(PaymentNotification.PayHerePaymentId)]);
        Assert.Equal(PaymentFieldLengths.NotifiedCode, notification[nameof(PaymentNotification.StatusCode)]);
        Assert.Equal(PaymentFieldLengths.NotifiedAmount, notification[nameof(PaymentNotification.Amount)]);
        Assert.Equal(PaymentFieldLengths.NotifiedCode, notification[nameof(PaymentNotification.Currency)]);
        Assert.Equal(PaymentFieldLengths.Reason, notification[nameof(PaymentNotification.Reason)]);
    }

    private static Dictionary<string, int?> PaymentColumns() => Columns<Payment>();

    // Building the model needs no database connection.
    private static Dictionary<string, int?> Columns<T>()
    {
        var options = new DbContextOptionsBuilder<PaymentsDbContext>();
        PaymentsDbContextOptions.Configure(options, "Host=127.0.0.1;Database=unused");
        using var db = new PaymentsDbContext(options.Options);
        return db.Model.FindEntityType(typeof(T))!.GetProperties().ToDictionary(p => p.Name, p => p.GetMaxLength());
    }
}
