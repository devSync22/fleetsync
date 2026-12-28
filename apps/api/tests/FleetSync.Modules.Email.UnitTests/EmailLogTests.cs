using FleetSync.Modules.Email.Contracts;
using FleetSync.Modules.Email.Domain;

namespace FleetSync.Modules.Email.UnitTests;

/// <summary>
/// The delivery state machine on <see cref="EmailLog"/>: Queued → Sending → Sent, or Retrying while attempts remain
/// and the error is transient, else Failed; manual retry and cancel; recovery of a send that never finished.
/// </summary>
public class EmailLogTests
{
    private static readonly DateTimeOffset Now = TestData.Now;

    [Fact]
    public void A_new_email_is_queued_for_now_with_no_attempts()
    {
        var log = TestData.NewLog();

        Assert.Equal(EmailDeliveryStatus.Queued, log.Status);
        Assert.Equal(0, log.AttemptCount);
        Assert.Equal(Now, log.NextRetryAt);
        Assert.Equal(Now, log.CreatedAt);
        Assert.True(log.CanCancel);
        Assert.False(log.CanRetry);
    }

    [Fact]
    public void A_redacted_email_keeps_no_body_or_template_data()
    {
        var log = TestData.NewLog(redact: true);

        Assert.True(log.IsBodyRedacted);
        Assert.Null(log.TextBody);
        Assert.Null(log.HtmlBody);
        Assert.Null(log.TemplateData);
    }

    [Fact]
    public void An_email_without_a_To_recipient_cannot_be_created()
    {
        Assert.Throws<ArgumentException>(() => EmailLog.Create(
            "noreply@fleetsync.local", null, null, [], null, null, "Subject", "Body", null, null, null,
            false, "Email", null, null, null, null, 3, Now));
    }

    [Fact]
    public void Claiming_counts_an_attempt_and_moves_to_sending()
    {
        var log = TestData.NewLog();

        log.ClaimForSending(Now.AddSeconds(5));

        Assert.Equal(EmailDeliveryStatus.Sending, log.Status);
        Assert.Equal(1, log.AttemptCount);
        Assert.Equal(Now.AddSeconds(5), log.LastAttemptAt);
        Assert.Null(log.NextRetryAt);
        Assert.False(log.CanCancel);
    }

    [Fact]
    public void A_sent_email_cannot_be_claimed_again()
    {
        var log = TestData.NewLog();
        log.ClaimForSending(Now);
        log.MarkSent("<id@fleetsync>", Now);

        Assert.Throws<InvalidOperationException>(() => log.ClaimForSending(Now));
    }

    [Fact]
    public void Marking_sent_records_the_provider_id_and_clears_the_last_error()
    {
        var log = TestData.NewLog();
        log.ClaimForSending(Now);
        log.RecordFailure("smtp.timeout", "Timed out", isTransient: true, Now.AddMinutes(1), Now);
        log.ClaimForSending(Now.AddMinutes(1));

        log.MarkSent(" <abc@fleetsync> ", Now.AddMinutes(1));

        Assert.Equal(EmailDeliveryStatus.Sent, log.Status);
        Assert.Equal(Now.AddMinutes(1), log.SentAt);
        Assert.Equal("<abc@fleetsync>", log.ProviderMessageId);
        Assert.Null(log.LastErrorCode);
        Assert.Null(log.LastErrorMessage);
        Assert.Null(log.NextRetryAt);
    }

    [Fact]
    public void Only_a_sending_email_can_be_marked_sent()
    {
        Assert.Throws<InvalidOperationException>(() => TestData.NewLog().MarkSent(null, Now));
    }

    [Fact]
    public void A_transient_failure_with_attempts_left_waits_for_a_retry()
    {
        var log = TestData.NewLog(maxAttempts: 3);
        log.ClaimForSending(Now);

        log.RecordFailure("smtp.unavailable", "Server busy", isTransient: true, Now.AddSeconds(30), Now);

        Assert.Equal(EmailDeliveryStatus.Retrying, log.Status);
        Assert.Equal(Now.AddSeconds(30), log.NextRetryAt);
        Assert.Equal("smtp.unavailable", log.LastErrorCode);
        Assert.True(log.CanCancel);
    }

    [Fact]
    public void A_transient_failure_on_the_last_attempt_fails_the_email()
    {
        var log = TestData.NewLog(maxAttempts: 2);
        log.ClaimForSending(Now);
        log.RecordFailure("smtp.unavailable", "Busy", isTransient: true, Now.AddSeconds(30), Now);
        log.ClaimForSending(Now.AddSeconds(30));

        log.RecordFailure("smtp.unavailable", "Busy", isTransient: true, Now.AddMinutes(2), Now.AddSeconds(30));

        Assert.Equal(EmailDeliveryStatus.Failed, log.Status);
        Assert.Equal(2, log.AttemptCount);
        Assert.Null(log.NextRetryAt);
        Assert.True(log.CanRetry);
    }

    [Fact]
    public void A_permanent_failure_fails_at_once_even_with_attempts_left()
    {
        var log = TestData.NewLog(maxAttempts: 4);
        log.ClaimForSending(Now);

        log.RecordFailure("email.invalid_address", "Invalid To email address.", isTransient: false, Now.AddSeconds(30), Now);

        Assert.Equal(EmailDeliveryStatus.Failed, log.Status);
        Assert.Null(log.NextRetryAt);
    }

    [Fact]
    public void Long_error_details_are_cut_to_the_column_sizes()
    {
        var log = TestData.NewLog();
        log.ClaimForSending(Now);

        log.RecordFailure(new string('c', 200), new string('m', 5_000), isTransient: false, Now, Now);

        Assert.Equal(EmailLog.MaxErrorCodeLength, log.LastErrorCode!.Length);
        Assert.Equal(EmailLog.MaxErrorMessageLength, log.LastErrorMessage!.Length);
    }

    [Fact]
    public void Only_a_sending_email_can_record_a_failure()
    {
        Assert.Throws<InvalidOperationException>(
            () => TestData.NewLog().RecordFailure("x", "y", isTransient: true, Now, Now));
    }

    [Fact]
    public void A_send_that_never_finished_is_retried_while_attempts_remain()
    {
        var log = TestData.NewLog(maxAttempts: 3);
        log.ClaimForSending(Now);

        log.RecoverStaleSending(Now.AddMinutes(1), Now.AddMinutes(10));

        Assert.Equal(EmailDeliveryStatus.Retrying, log.Status);
        Assert.Equal(Now.AddMinutes(1), log.NextRetryAt);
        Assert.Equal("email.worker_timeout", log.LastErrorCode);
    }

    [Fact]
    public void A_send_that_never_finished_on_the_last_attempt_fails()
    {
        var log = TestData.NewLog(maxAttempts: 1);
        log.ClaimForSending(Now);

        log.RecoverStaleSending(Now.AddMinutes(1), Now.AddMinutes(10));

        Assert.Equal(EmailDeliveryStatus.Failed, log.Status);
        Assert.Null(log.NextRetryAt);
    }

    [Fact]
    public void Only_a_sending_email_can_be_recovered_as_stale()
    {
        Assert.Throws<InvalidOperationException>(() => TestData.NewLog().RecoverStaleSending(Now, Now));
    }

    [Fact]
    public void A_manual_retry_requeues_a_failed_email_and_allows_one_more_attempt()
    {
        var log = TestData.NewLog(maxAttempts: 1);
        log.ClaimForSending(Now);
        log.RecordFailure("smtp.auth", "Auth failed", isTransient: false, Now, Now);

        log.QueueManualRetry(Now.AddHours(1));

        Assert.Equal(EmailDeliveryStatus.Queued, log.Status);
        Assert.Equal(2, log.MaxAttempts);
        Assert.Equal(Now.AddHours(1), log.NextRetryAt);
        Assert.Null(log.LastErrorCode);
        Assert.Null(log.LastErrorMessage);
    }

    [Fact]
    public void A_manual_retry_keeps_the_limit_when_attempts_are_left()
    {
        var log = TestData.NewLog(maxAttempts: 4);
        log.Cancel(Now);

        log.QueueManualRetry(Now);

        Assert.Equal(EmailDeliveryStatus.Queued, log.Status);
        Assert.Equal(4, log.MaxAttempts);
    }

    [Theory]
    [InlineData(EmailDeliveryStatus.Queued)]
    [InlineData(EmailDeliveryStatus.Sending)]
    [InlineData(EmailDeliveryStatus.Sent)]
    public void Only_failed_or_cancelled_emails_can_be_retried(EmailDeliveryStatus status)
    {
        var log = InStatus(status);

        Assert.False(log.CanRetry);
        Assert.Throws<InvalidOperationException>(() => log.QueueManualRetry(Now));
    }

    [Theory]
    [InlineData(EmailDeliveryStatus.Queued)]
    [InlineData(EmailDeliveryStatus.Retrying)]
    public void A_queued_or_retrying_email_can_be_cancelled(EmailDeliveryStatus status)
    {
        var log = InStatus(status);

        log.Cancel(Now.AddMinutes(3));

        Assert.Equal(EmailDeliveryStatus.Cancelled, log.Status);
        Assert.Null(log.NextRetryAt);
        Assert.Equal(Now.AddMinutes(3), log.UpdatedAt);
    }

    [Theory]
    [InlineData(EmailDeliveryStatus.Sending)]
    [InlineData(EmailDeliveryStatus.Sent)]
    [InlineData(EmailDeliveryStatus.Failed)]
    [InlineData(EmailDeliveryStatus.Cancelled)]
    public void Other_emails_cannot_be_cancelled(EmailDeliveryStatus status)
    {
        var log = InStatus(status);

        Assert.False(log.CanCancel);
        Assert.Throws<InvalidOperationException>(() => log.Cancel(Now));
    }

    private static readonly string Checksum = new('A', EmailAttachment.ChecksumLength);

    [Fact]
    public void Attachments_are_numbered_in_the_order_they_are_added()
    {
        var log = TestData.NewLog();

        var first = log.AddAttachment(" pod.pdf ", "application/pdf", 10, Checksum, null, " 2026/12/a.bin ", Now);
        var second = log.AddAttachment("photo.jpg", "image/jpeg", 20, Checksum, null, null, Now);

        Assert.Equal([first, second], log.Attachments);
        Assert.Equal([0, 1], log.Attachments.Select(a => a.SortOrder));
        Assert.Equal(log.Id, first.EmailLogId);
        Assert.Equal("pod.pdf", first.FileName);
        Assert.Equal("2026/12/a.bin", first.StorageKey);
        Assert.Equal(new string('a', EmailAttachment.ChecksumLength), first.Sha256Checksum);
        Assert.Null(second.StorageKey);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("")]
    public void An_attachment_needs_a_full_sha256_checksum(string checksum)
    {
        Assert.ThrowsAny<ArgumentException>(
            () => TestData.NewLog().AddAttachment("pod.pdf", "application/pdf", 10, checksum, null, null, Now));
    }

    [Fact]
    public void An_attachment_cannot_be_empty()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => TestData.NewLog().AddAttachment("pod.pdf", "application/pdf", 0, Checksum, null, null, Now));
    }

    /// <summary>Drives a new log into <paramref name="status"/> through the real transitions.</summary>
    private static EmailLog InStatus(EmailDeliveryStatus status)
    {
        var log = TestData.NewLog(maxAttempts: 3);
        switch (status)
        {
            case EmailDeliveryStatus.Queued:
                break;
            case EmailDeliveryStatus.Sending:
                log.ClaimForSending(Now);
                break;
            case EmailDeliveryStatus.Retrying:
                log.ClaimForSending(Now);
                log.RecordFailure("smtp.busy", "Busy", isTransient: true, Now.AddSeconds(30), Now);
                break;
            case EmailDeliveryStatus.Sent:
                log.ClaimForSending(Now);
                log.MarkSent(null, Now);
                break;
            case EmailDeliveryStatus.Failed:
                log.ClaimForSending(Now);
                log.RecordFailure("smtp.auth", "Auth failed", isTransient: false, Now, Now);
                break;
            case EmailDeliveryStatus.Cancelled:
                log.Cancel(Now);
                break;
        }

        Assert.Equal(status, log.Status);
        return log;
    }
}
