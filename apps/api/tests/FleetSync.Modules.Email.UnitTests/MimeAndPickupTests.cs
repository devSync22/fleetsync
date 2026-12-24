using System.Text;
using FleetSync.Modules.Email.Contracts;
using FleetSync.Modules.Email.Infrastructure.Delivery;
using FleetSync.Modules.Email.Infrastructure.Storage;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using MimeKit;

namespace FleetSync.Modules.Email.UnitTests;

/// <summary>
/// <see cref="MimeMessageFactory"/> (the MIME message both transports send) and <see cref="PickupEmailTransport"/> (the
/// .eml file Development and the VM write): addresses, headers, attachments, and Bcc never appearing in the output.
/// </summary>
public sealed class MimeAndPickupTests : IDisposable
{
    private readonly string _root = TestData.TempFolder();
    private readonly EmailOptions _options = new()
    {
        PickupDirectory = "pickup",
        AttachmentSpoolPath = "spool",
        FromAddress = "noreply@fleetsync.lk",
        FromName = "FleetSync",
        ReplyToAddress = "ops@fleetsync.lk",
    };

    private readonly FakeTimeProvider _clock = new(TestData.Now);
    private readonly FileSystemAttachmentStorage _storage;
    private readonly MimeMessageFactory _factory;

    public MimeAndPickupTests()
    {
        _storage = new FileSystemAttachmentStorage(Options.Create(_options), TestData.Environment(_root), _clock);
        _factory = new MimeMessageFactory(Options.Create(_options), _storage, _clock);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static EmailDispatchMessage Message(
        IReadOnlyDictionary<string, string>? headers = null,
        IReadOnlyList<EmailDispatchAttachment>? attachments = null,
        string fromAddress = "",
        string? replyTo = null) => new(
        EmailLogId: Guid.NewGuid(),
        FromAddress: fromAddress,
        FromName: null,
        ReplyToAddress: replyTo,
        To: [new EmailRecipient("kasun@example.lk", "Kasun Perera")],
        Cc: [new EmailRecipient("nimal@example.lk")],
        Bcc: [new EmailRecipient("audit@fleetsync.lk")],
        Subject: "Trip assigned: TRP-2208",
        TextBody: "Trip TRP-2208 has been assigned.",
        HtmlBody: "<p>Trip <strong>TRP-2208</strong> has been assigned.</p>",
        Headers: headers,
        Attachments: attachments);

    [Fact]
    public async Task Builds_the_message_with_defaults_for_from_and_reply_to()
    {
        var mime = await _factory.CreateAsync(Message());

        Assert.Equal("\"FleetSync\" <noreply@fleetsync.lk>", mime.From.ToString());
        Assert.Equal("ops@fleetsync.lk", mime.ReplyTo.Mailboxes.Single().Address);
        Assert.Equal("\"Kasun Perera\" <kasun@example.lk>", mime.To.ToString());
        Assert.Equal("nimal@example.lk", mime.Cc.Mailboxes.Single().Address);
        Assert.Equal("audit@fleetsync.lk", mime.Bcc.Mailboxes.Single().Address);
        Assert.Equal("Trip assigned: TRP-2208", mime.Subject);
        Assert.Equal(TestData.Now, mime.Date);
        Assert.Equal("Trip TRP-2208 has been assigned.", mime.TextBody?.Trim());
        Assert.Contains("<strong>TRP-2208</strong>", mime.HtmlBody);
    }

    [Fact]
    public async Task The_message_can_override_from_and_reply_to()
    {
        var mime = await _factory.CreateAsync(Message(fromAddress: "trips@fleetsync.lk", replyTo: "coordinator@fleetsync.lk"));

        Assert.Equal("trips@fleetsync.lk", mime.From.Mailboxes.Single().Address);
        Assert.Equal("coordinator@fleetsync.lk", mime.ReplyTo.Mailboxes.Single().Address);
    }

    [Fact]
    public async Task Custom_headers_are_added_but_reserved_ones_are_ignored()
    {
        var mime = await _factory.CreateAsync(Message(headers: new Dictionary<string, string>
        {
            ["X-FleetSync-Trip"] = "TRP-2208",
            ["Subject"] = "Spoofed",
            ["bcc"] = "spy@example.com",
            [" "] = "ignored",
        }));

        Assert.Equal("TRP-2208", mime.Headers["X-FleetSync-Trip"]);
        Assert.Equal("Trip assigned: TRP-2208", mime.Subject);
        Assert.DoesNotContain(mime.Bcc.Mailboxes, m => m.Address == "spy@example.com");
    }

    [Theory]
    [InlineData("X-Note", "line one\r\nBcc: spy@example.com")]
    [InlineData("X-Bad\nName", "value")]
    public async Task Header_injection_is_a_permanent_failure(string name, string value)
    {
        var error = await Assert.ThrowsAsync<EmailDeliveryException>(
            () => _factory.CreateAsync(Message(headers: new Dictionary<string, string> { [name] = value })));

        Assert.Equal("email.invalid_header", error.ErrorCode);
        Assert.False(error.IsTransient);
    }

    [Fact]
    public async Task An_invalid_address_is_a_permanent_failure()
    {
        var message = Message() with { To = [new EmailRecipient("not an address")] };

        var error = await Assert.ThrowsAsync<EmailDeliveryException>(() => _factory.CreateAsync(message));

        Assert.Equal("email.invalid_address", error.ErrorCode);
        Assert.False(error.IsTransient);
    }

    [Fact]
    public async Task A_message_without_To_recipients_is_a_permanent_failure()
    {
        var error = await Assert.ThrowsAsync<EmailDeliveryException>(() => _factory.CreateAsync(Message() with { To = [] }));

        Assert.Equal("email.invalid_message", error.ErrorCode);
    }

    [Fact]
    public async Task Attachments_come_from_inline_bytes_or_the_spool()
    {
        var key = await _storage.SaveAsync(new MemoryStream(Encoding.UTF8.GetBytes("spooled photo")));

        var mime = await _factory.CreateAsync(Message(attachments:
        [
            new EmailDispatchAttachment("pod.pdf", "application/pdf", 6, Content: Encoding.UTF8.GetBytes("%PDF-1")),
            new EmailDispatchAttachment("photo.jpg", "image/jpeg", 13, StorageKey: key),
        ]));

        var parts = mime.Attachments.OfType<MimePart>().ToList();
        Assert.Equal(["pod.pdf", "photo.jpg"], parts.Select(p => p.FileName));
        Assert.Equal("application/pdf", parts[0].ContentType.MimeType);
        Assert.Equal("spooled photo", Decode(parts[1]));
    }

    [Fact]
    public async Task A_spooled_attachment_that_is_gone_is_a_permanent_failure()
    {
        var message = Message(attachments: [new EmailDispatchAttachment("photo.jpg", "image/jpeg", 10, StorageKey: "2026/12/gone.bin")]);

        var error = await Assert.ThrowsAsync<EmailDeliveryException>(() => _factory.CreateAsync(message));

        Assert.Equal("email.attachment_missing", error.ErrorCode);
        Assert.False(error.IsTransient);
    }

    [Fact]
    public async Task An_attachment_with_no_content_and_no_key_is_a_permanent_failure()
    {
        var message = Message(attachments: [new EmailDispatchAttachment("empty.pdf", "application/pdf", 0)]);

        var error = await Assert.ThrowsAsync<EmailDeliveryException>(() => _factory.CreateAsync(message));

        Assert.Equal("email.invalid_attachment", error.ErrorCode);
    }

    [Fact]
    public async Task An_unparseable_content_type_falls_back_to_octet_stream()
    {
        var mime = await _factory.CreateAsync(Message(attachments:
            [new EmailDispatchAttachment("data", "not a type", 3, Content: new byte[] { 1, 2, 3 })]));

        Assert.Equal("application/octet-stream", mime.Attachments.OfType<MimePart>().Single().ContentType.MimeType);
    }

    [Fact]
    public async Task Pickup_writes_an_eml_file_without_the_Bcc_header()
    {
        var transport = new PickupEmailTransport(
            _factory, Options.Create(_options), TestData.Environment(_root), _clock, NullLogger<PickupEmailTransport>.Instance);

        var result = await transport.SendAsync(Message());

        var file = Assert.Single(Directory.GetFiles(Path.Combine(_root, "pickup"), "*.eml"));
        Assert.StartsWith("20261224-093000-000-", Path.GetFileName(file));
        Assert.DoesNotContain("kasun", Path.GetFileName(file), StringComparison.OrdinalIgnoreCase);

        // The raw file never names the Bcc recipient.
        var eml = await File.ReadAllTextAsync(file);
        Assert.DoesNotContain("audit@fleetsync.lk", eml);
        Assert.DoesNotContain("Bcc:", eml, StringComparison.OrdinalIgnoreCase);

        // Read back, it is the same message the factory built.
        var saved = await MimeMessage.LoadAsync(file);
        Assert.Equal("kasun@example.lk", saved.To.Mailboxes.Single().Address);
        Assert.Equal("nimal@example.lk", saved.Cc.Mailboxes.Single().Address);
        Assert.Empty(saved.Bcc);
        Assert.Equal("Trip assigned: TRP-2208", saved.Subject);
        Assert.Equal(saved.MessageId, result.ProviderMessageId);
    }

    private static string Decode(MimePart part)
    {
        Assert.NotNull(part.Content);
        using var stream = new MemoryStream();
        part.Content.DecodeTo(stream);
        return Encoding.UTF8.GetString(stream.ToArray());
    }
}
