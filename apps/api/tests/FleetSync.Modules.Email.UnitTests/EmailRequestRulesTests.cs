using FleetSync.Modules.Email.Application.Sending;
using FleetSync.Modules.Email.Contracts;
using FluentValidation.TestHelper;
using Microsoft.Extensions.Options;

namespace FleetSync.Modules.Email.UnitTests;

/// <summary>
/// What a send request must satisfy (<see cref="EmailMessageRequestValidator"/>, <see cref="EmailAttachmentRules"/>,
/// <see cref="EmailValidationHelpers"/>): recipients and their limit, subject/body or a known template, and attachment
/// count, size, type and name.
/// </summary>
public class EmailRequestRulesTests
{
    private static readonly EmailRecipient Kasun = new("kasun@example.lk", "Kasun Perera");

    private static EmailMessageRequestValidator Validator(Action<EmailLimitOptions>? limits = null)
    {
        var options = new EmailOptions();
        limits?.Invoke(options.Limits);
        return new EmailMessageRequestValidator(Options.Create(options), new InMemoryEmailTemplateRenderer());
    }

    private static EmailMessageRequest Plain(params EmailAttachmentInput[] attachments) => new(
        To: [Kasun],
        Subject: "Trip assigned: TRP-2208",
        TextBody: "Trip TRP-2208 has been assigned.",
        Attachments: attachments.Length > 0 ? attachments : null);

    private static EmailAttachmentInput File(string name, string type = "application/pdf", int bytes = 100) =>
        new(name, type, new byte[bytes]);

    [Fact]
    public void A_plain_email_with_a_subject_and_body_is_valid()
    {
        Validator().TestValidate(Plain()).ShouldNotHaveAnyValidationErrors();
    }

    [Fact]
    public void At_least_one_To_recipient_is_required()
    {
        Validator().TestValidate(Plain() with { To = [] })
            .ShouldHaveValidationErrorFor(r => r.To)
            .WithErrorMessage("At least one To recipient is required.");
    }

    [Theory]
    [InlineData("not-an-address")]
    [InlineData("")]
    public void Every_recipient_needs_a_valid_address(string email)
    {
        var result = Validator().TestValidate(Plain() with
        {
            To = [new EmailRecipient(email)],
            Cc = [new EmailRecipient(email)],
            Bcc = [new EmailRecipient(email)],
        });

        result.ShouldHaveValidationErrorFor("To[0].Email").WithErrorMessage("Recipient email address is invalid.");
        result.ShouldHaveValidationErrorFor("Cc[0].Email").WithErrorMessage("Cc email address is invalid.");
        result.ShouldHaveValidationErrorFor("Bcc[0].Email").WithErrorMessage("Bcc email address is invalid.");
    }

    [Fact]
    public void Combined_unique_recipients_cannot_exceed_the_limit()
    {
        var validator = Validator(l => l.MaxRecipientsPerMessage = 2);

        var tooMany = Plain() with { Cc = [new EmailRecipient("a@example.lk"), new EmailRecipient("b@example.lk")] };
        validator.TestValidate(tooMany).ShouldHaveValidationErrorFor("To")
            .WithErrorMessage("Combined recipients cannot exceed 2.");

        // The same address twice (any case) counts once per list.
        var duplicates = Plain() with { To = [Kasun, new EmailRecipient("KASUN@example.lk")], Cc = [new EmailRecipient("b@example.lk")] };
        validator.TestValidate(duplicates).ShouldNotHaveAnyValidationErrors();
    }

    [Fact]
    public void A_subject_and_a_body_are_needed_without_a_template()
    {
        var result = Validator().TestValidate(new EmailMessageRequest(To: [Kasun]));

        result.ShouldHaveValidationErrorFor(r => r.Subject).WithErrorMessage("Subject is required when TemplateKey is not provided.");
        result.ShouldHaveValidationErrorFor("TextBody").WithErrorMessage("Provide TextBody, HtmlBody, or a registered TemplateKey.");
    }

    [Fact]
    public void An_html_body_alone_is_enough()
    {
        Validator().TestValidate(Plain() with { TextBody = null, HtmlBody = "<p>Hi</p>" }).ShouldNotHaveAnyValidationErrors();
    }

    [Fact]
    public void A_known_template_needs_no_subject_or_body()
    {
        var request = new EmailMessageRequest(
            To: [Kasun], TemplateKey: "trips.assigned",
            TemplateVariables: new Dictionary<string, string> { ["tripNumber"] = "TRP-2208" });

        Validator().TestValidate(request).ShouldNotHaveAnyValidationErrors();
    }

    [Fact]
    public void An_unknown_template_is_refused()
    {
        Validator().TestValidate(new EmailMessageRequest(To: [Kasun], TemplateKey: "trips.nope"))
            .ShouldHaveValidationErrorFor(r => r.TemplateKey)
            .WithErrorMessage("Unknown email template key.");
    }

    [Fact]
    public void Text_limits_are_enforced()
    {
        var result = Validator().TestValidate(Plain() with
        {
            Subject = new string('s', 301),
            SourceModule = new string('m', 51),
            CorrelationType = new string('t', 51),
            CorrelationId = new string('i', 101),
            IdempotencyKey = new string('k', 121),
            ReplyTo = "not an address",
        });

        result.ShouldHaveValidationErrorFor(r => r.Subject);
        result.ShouldHaveValidationErrorFor(r => r.SourceModule);
        result.ShouldHaveValidationErrorFor(r => r.CorrelationType);
        result.ShouldHaveValidationErrorFor(r => r.CorrelationId);
        result.ShouldHaveValidationErrorFor(r => r.IdempotencyKey);
        result.ShouldHaveValidationErrorFor(r => r.ReplyTo).WithErrorMessage("ReplyTo must be a valid email address.");
    }

    [Fact]
    public void The_number_of_attachments_is_limited()
    {
        var validator = Validator(l => l.MaxAttachmentsPerMessage = 1);

        validator.TestValidate(Plain(File("a.pdf"), File("b.pdf")))
            .ShouldHaveValidationErrorFor(r => r.Attachments)
            .WithErrorMessage("At most 1 attachments are allowed per email.");
    }

    [Fact]
    public void Each_attachment_must_be_between_1_byte_and_the_size_limit()
    {
        var validator = Validator(l => l.MaxAttachmentSizeBytes = 100);

        validator.TestValidate(Plain(File("empty.pdf", bytes: 0))).ShouldHaveValidationErrorFor("Attachments[0].Content");
        validator.TestValidate(Plain(File("big.pdf", bytes: 101))).ShouldHaveValidationErrorFor("Attachments[0].Content")
            .WithErrorMessage("Each attachment must be between 1 and 100 bytes.");
        validator.TestValidate(Plain(File("ok.pdf", bytes: 100))).ShouldNotHaveAnyValidationErrors();
    }

    [Fact]
    public void All_attachments_together_are_limited()
    {
        var validator = Validator(l =>
        {
            l.MaxAttachmentSizeBytes = 100;
            l.MaxTotalAttachmentSizeBytes = 150;
        });

        validator.TestValidate(Plain(File("a.pdf", bytes: 100), File("b.pdf", bytes: 100)))
            .ShouldHaveValidationErrorFor(r => r.Attachments)
            .WithErrorMessage("Total attachment size cannot exceed 150 bytes.");
    }

    [Theory]
    [InlineData("setup.exe", "application/pdf")]
    [InlineData("script.PS1", "text/plain")]
    [InlineData("invoice.pdf", "application/x-msdownload")]
    [InlineData("invoice.pdf", "text/javascript; charset=utf-8")]
    public void Executables_and_scripts_are_refused_by_name_or_type(string name, string type)
    {
        Validator().TestValidate(Plain(File(name, type)))
            .ShouldHaveValidationErrorFor("Attachments[0].FileName")
            .WithErrorMessage("Executable or script attachments are not permitted.");
    }

    [Theory]
    [InlineData("pdf")]
    [InlineData("")]
    [InlineData("application/")]
    public void An_attachment_needs_a_real_mime_type(string type)
    {
        Validator().TestValidate(Plain(File("pod.pdf", type)))
            .ShouldHaveValidationErrorFor("Attachments[0].ContentType");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("../")]
    public void An_attachment_needs_a_file_name(string name)
    {
        Validator().TestValidate(Plain(File(name)))
            .ShouldHaveValidationErrorFor("Attachments[0].FileName")
            .WithErrorMessage("Attachment file name is required.");
    }

    [Theory]
    [InlineData("../../etc/passwd", "passwd")]
    [InlineData(@"..\..\Windows\win.ini", "win.ini")]
    [InlineData("C:/Users/Kasun/pod.pdf", "pod.pdf")]
    [InlineData("  delivery note.pdf  ", "delivery note.pdf")]
    [InlineData(null, "")]
    public void File_names_are_reduced_to_a_safe_leaf_name(string? input, string expected)
    {
        Assert.Equal(expected, EmailAttachmentRules.SanitizeFileName(input));
    }

    [Fact]
    public void Very_long_file_names_keep_their_last_255_characters()
    {
        var name = new string('n', 300) + ".pdf";

        var cleaned = EmailAttachmentRules.SanitizeFileName(name);

        Assert.Equal(255, cleaned.Length);
        Assert.EndsWith(".pdf", cleaned);
    }

    [Fact]
    public void Recipients_are_deduplicated_ignoring_case_and_blanks()
    {
        var result = EmailValidationHelpers.DeduplicateRecipients(
        [
            new EmailRecipient(" Kasun@Example.lk ", " Kasun "),
            new EmailRecipient("kasun@example.lk", "Someone else"),
            new EmailRecipient("  "),
            new EmailRecipient("nimal@example.lk", "  "),
        ]);

        Assert.Equal(
            [new EmailRecipient("kasun@example.lk", "Kasun"), new EmailRecipient("nimal@example.lk")],
            result);
    }

    [Theory]
    [InlineData("kasun@example.lk", true)]
    [InlineData("Kasun Perera <kasun@example.lk>", true)]
    [InlineData("kasun", false)]
    [InlineData(null, false)]
    public void Email_addresses_are_checked_with_MimeKit(string? email, bool valid)
    {
        Assert.Equal(valid, EmailValidationHelpers.IsValidEmailAddress(email));
    }

    [Fact]
    public void A_test_email_needs_a_valid_recipient()
    {
        var validator = new SendTestEmailRequestValidator();

        validator.TestValidate(new SendTestEmailRequest("admin@fleetsync.local")).ShouldNotHaveAnyValidationErrors();
        validator.TestValidate(new SendTestEmailRequest("nope")).ShouldHaveValidationErrorFor(r => r.To);
        validator.TestValidate(new SendTestEmailRequest("admin@fleetsync.local", Body: new string('b', 10_001)))
            .ShouldHaveValidationErrorFor(r => r.Body);
    }
}
