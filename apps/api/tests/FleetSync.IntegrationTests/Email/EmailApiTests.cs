using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FleetSync.Application.Security;
using FleetSync.IntegrationTests.Auth;
using static FleetSync.IntegrationTests.Auth.AuthTestHelpers;
using static FleetSync.IntegrationTests.Email.EmailTestHelpers;
using static FleetSync.IntegrationTests.Orders.OrdersTestHelpers;

namespace FleetSync.IntegrationTests.Email;

/// <summary>
/// The Fleet Administrator's email endpoints (/api/emails): access, sending (JSON and multipart), limits,
/// idempotency, the delivery log, retry/cancel rules, and delivery through the Pickup transport.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class EmailApiTests(AuthApiFactory factory)
{
    private HttpClient Admin() => ClientFor(factory, FleetSyncRoles.FleetAdministrator);

    // ---- Access -------------------------------------------------------------------------------------------

    [Fact]
    public async Task Anonymous_callers_are_refused()
    {
        var anonymous = factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/emails")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await anonymous.PostAsJsonAsync("/api/emails", Message(UniqueCorrelation()))).StatusCode);
    }

    [Theory]
    [InlineData(FleetSyncRoles.Coordinator)]
    [InlineData(FleetSyncRoles.Customer)]
    [InlineData(FleetSyncRoles.Owner)]
    [InlineData(FleetSyncRoles.Driver)]
    public async Task Only_a_fleet_administrator_may_use_the_email_endpoints(string role)
    {
        var client = ClientFor(factory, role);
        var id = await SaveFailedEmailAsync(factory, UniqueCorrelation());

        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/emails")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"/api/emails/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.PostAsJsonAsync("/api/emails", Message(UniqueCorrelation()))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync($"/api/emails/{id}/retry", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync($"/api/emails/{id}/cancel", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.PostAsJsonAsync("/api/emails/test", new { to = "admin@example.lk" })).StatusCode);
    }

    [Fact]
    public async Task A_signed_in_fleet_administrator_account_can_list_emails()
    {
        var admin = await CreateAdminClientAsync(factory);

        var response = await admin.GetAsync("/api/emails");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    // ---- Sending ------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_json_send_is_queued_and_its_details_are_readable()
    {
        var correlation = UniqueCorrelation();
        var admin = Admin();

        var response = await admin.PostAsJsonAsync("/api/emails", Message(correlation));

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var body = await ReadJsonAsync(response);
        var id = body.GetProperty("emailLogId").GetGuid();
        Assert.Equal("queued", body.GetProperty("status").GetString());
        Assert.False(body.GetProperty("deduplicated").GetBoolean());
        Assert.Equal($"/api/emails/{id}", response.Headers.Location?.OriginalString);

        var detail = await GetAsync(admin, id);
        Assert.Equal($"Trip assigned {correlation}", detail.GetProperty("subject").GetString());
        Assert.Equal("Trip TRP-2208 has been assigned to you.", detail.GetProperty("textBody").GetString());
        Assert.Equal("kasun@example.lk", detail.GetProperty("to")[0].GetProperty("email").GetString());
        Assert.Equal("Trips", detail.GetProperty("sourceModule").GetString());
        Assert.Equal(0, detail.GetProperty("attemptCount").GetInt32());
        Assert.NotEqual(JsonValueKindNull, detail.GetProperty("requestedByUserId").ValueKind);
    }

    [Fact]
    public async Task A_multipart_send_with_metadata_stores_the_attached_files()
    {
        var correlation = UniqueCorrelation();
        var admin = Admin();
        using var form = new MultipartFormDataContent
        {
            { new StringContent(System.Text.Json.JsonSerializer.Serialize(Message(correlation))), "metadata" },
            { FilePart("delivery-note.pdf", "application/pdf", "%PDF-1.4 delivery note"u8.ToArray()), "files", "delivery-note.pdf" },
            { FilePart("receipt.png", "image/png", [0x89, 0x50, 0x4E, 0x47]), "files", "receipt.png" },
        };

        var response = await admin.PostAsync("/api/emails", form);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var id = (await ReadJsonAsync(response)).GetProperty("emailLogId").GetGuid();
        var attachments = (await GetAsync(admin, id)).GetProperty("attachments");
        Assert.Equal(2, attachments.GetArrayLength());
        Assert.Equal("delivery-note.pdf", attachments[0].GetProperty("fileName").GetString());
        Assert.Equal("application/pdf", attachments[0].GetProperty("contentType").GetString());
        Assert.Equal(22, attachments[0].GetProperty("sizeBytes").GetInt64());
        Assert.Equal(64, attachments[0].GetProperty("sha256Checksum").GetString()!.Length);
        Assert.Equal("receipt.png", attachments[1].GetProperty("fileName").GetString());
    }

    [Fact]
    public async Task A_multipart_send_can_use_plain_form_fields()
    {
        var correlation = UniqueCorrelation();
        var admin = Admin();
        using var form = new MultipartFormDataContent
        {
            { new StringContent("nimal@example.lk"), "to" },
            { new StringContent("sunil@example.lk"), "to" },
            { new StringContent($"Monthly report {correlation}"), "subject" },
            { new StringContent("Attached."), "textBody" },
            { new StringContent(correlation), "correlationId" },
        };

        var response = await admin.PostAsync("/api/emails", form);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var detail = await GetAsync(admin, (await ReadJsonAsync(response)).GetProperty("emailLogId").GetGuid());
        Assert.Equal(2, detail.GetProperty("to").GetArrayLength());
        Assert.Equal("Email", detail.GetProperty("sourceModule").GetString());
    }

    [Fact]
    public async Task A_send_without_recipients_or_subject_is_rejected()
    {
        var response = await Admin().PostAsJsonAsync("/api/emails", new { to = Array.Empty<object>(), textBody = "Hi" });

        var problem = await AssertProblemAsync(response, HttpStatusCode.BadRequest, "validation_failed");
        Assert.True(problem.GetProperty("errors").TryGetProperty("to", out _));
    }

    [Fact]
    public async Task A_send_with_unreadable_metadata_json_is_rejected()
    {
        using var form = new MultipartFormDataContent { { new StringContent("{not json"), "metadata" } };

        var response = await Admin().PostAsync("/api/emails", form);

        var problem = await AssertProblemAsync(response, HttpStatusCode.BadRequest, "validation_failed");
        Assert.True(problem.GetProperty("errors").TryGetProperty("metadata", out _));
    }

    [Fact]
    public async Task A_send_with_another_content_type_is_rejected()
    {
        using var content = new StringContent("to=kasun@example.lk", System.Text.Encoding.UTF8, "text/plain");

        var response = await Admin().PostAsync("/api/emails", content);

        // The endpoint's Accepts(...) metadata refuses it before the handler runs.
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
    }

    // ---- Attachment limits --------------------------------------------------------------------------------

    [Fact]
    public async Task More_attachments_than_allowed_are_rejected()
    {
        using var form = new MultipartFormDataContent
        {
            { new StringContent(System.Text.Json.JsonSerializer.Serialize(Message(UniqueCorrelation()))), "metadata" },
        };
        for (var i = 0; i < 6; i++)
        {
            form.Add(FilePart($"page-{i}.pdf", "application/pdf", [1, 2, 3]), "files", $"page-{i}.pdf");
        }

        var response = await Admin().PostAsync("/api/emails", form);

        var problem = await AssertProblemAsync(response, HttpStatusCode.BadRequest, "validation_failed");
        Assert.True(problem.GetProperty("errors").TryGetProperty("attachments", out _));
    }

    [Fact]
    public async Task An_attachment_over_the_size_limit_is_rejected()
    {
        using var form = new MultipartFormDataContent
        {
            { new StringContent(System.Text.Json.JsonSerializer.Serialize(Message(UniqueCorrelation()))), "metadata" },
            { FilePart("scan.pdf", "application/pdf", new byte[5 * 1024 * 1024 + 1]), "files", "scan.pdf" },
        };

        var response = await Admin().PostAsync("/api/emails", form);

        var problem = await AssertProblemAsync(response, HttpStatusCode.BadRequest, "validation_failed");
        Assert.True(problem.GetProperty("errors").TryGetProperty("attachments", out _));
    }

    [Fact]
    public async Task An_empty_attachment_is_rejected()
    {
        using var form = new MultipartFormDataContent
        {
            { new StringContent(System.Text.Json.JsonSerializer.Serialize(Message(UniqueCorrelation()))), "metadata" },
            { FilePart("empty.pdf", "application/pdf", []), "files", "empty.pdf" },
        };

        var response = await Admin().PostAsync("/api/emails", form);

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "validation_failed");
    }

    [Theory]
    [InlineData("setup.exe", "application/octet-stream")]
    [InlineData("invoice.pdf", "application/x-msdownload")]
    public async Task An_executable_attachment_is_rejected(string fileName, string contentType)
    {
        var correlation = UniqueCorrelation();
        object[] attachments = [new { fileName, contentType, contentBase64 = Convert.ToBase64String([1, 2, 3]) }];

        var response = await Admin().PostAsJsonAsync("/api/emails", Message(correlation, attachments: attachments));

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "validation_failed");
        var list = await ReadJsonAsync(await Admin().GetAsync($"/api/emails?correlationId={correlation}"));
        Assert.Equal(0, list.GetProperty("totalCount").GetInt32());
    }

    [Fact]
    public async Task Attachment_content_that_is_not_base64_is_rejected()
    {
        object[] attachments = [new { fileName = "note.txt", contentType = "text/plain", contentBase64 = "not base64!" }];

        var response = await Admin().PostAsJsonAsync("/api/emails", Message(UniqueCorrelation(), attachments: attachments));

        var problem = await AssertProblemAsync(response, HttpStatusCode.BadRequest, "validation_failed");
        Assert.True(problem.GetProperty("errors").TryGetProperty("attachments[0].contentBase64", out _));
    }

    // ---- Idempotency --------------------------------------------------------------------------------------

    [Fact]
    public async Task A_repeated_idempotency_key_returns_the_first_email_instead_of_queuing_another()
    {
        var correlation = UniqueCorrelation();
        var key = $"trip-assigned-{Guid.NewGuid():N}";
        var admin = Admin();

        var first = await ReadJsonAsync(await admin.PostAsJsonAsync("/api/emails", Message(correlation, key)));
        var secondResponse = await admin.PostAsJsonAsync("/api/emails", Message(correlation, key));

        Assert.Equal(HttpStatusCode.Accepted, secondResponse.StatusCode);
        var second = await ReadJsonAsync(secondResponse);
        Assert.Equal(first.GetProperty("emailLogId").GetGuid(), second.GetProperty("emailLogId").GetGuid());
        Assert.False(first.GetProperty("deduplicated").GetBoolean());
        Assert.True(second.GetProperty("deduplicated").GetBoolean());

        var list = await ReadJsonAsync(await admin.GetAsync($"/api/emails?correlationId={correlation}"));
        Assert.Equal(1, list.GetProperty("totalCount").GetInt32());
    }

    [Fact]
    public async Task Concurrent_sends_with_one_idempotency_key_queue_a_single_email()
    {
        var correlation = UniqueCorrelation();
        var key = $"concurrent-{Guid.NewGuid():N}";
        var admin = Admin();

        var responses = await Task.WhenAll(Enumerable.Range(0, 5)
            .Select(_ => admin.PostAsJsonAsync("/api/emails", Message(correlation, key))));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Accepted, r.StatusCode));
        var ids = new HashSet<Guid>();
        foreach (var response in responses)
        {
            ids.Add((await ReadJsonAsync(response)).GetProperty("emailLogId").GetGuid());
        }

        Assert.Single(ids);
        var list = await ReadJsonAsync(await admin.GetAsync($"/api/emails?correlationId={correlation}"));
        Assert.Equal(1, list.GetProperty("totalCount").GetInt32());
    }

    // ---- Delivery log -------------------------------------------------------------------------------------

    [Fact]
    public async Task The_log_lists_newest_first_with_status_counts_and_filters()
    {
        var correlation = UniqueCorrelation();
        var admin = Admin();
        var older = await SendAsync(admin, correlation);
        var newer = await SendAsync(admin, correlation);
        var failed = await SaveFailedEmailAsync(factory, correlation);

        var all = await ReadJsonAsync(await admin.GetAsync($"/api/emails?correlationId={correlation}"));

        Assert.Equal(3, all.GetProperty("totalCount").GetInt32());
        Assert.Equal(1, all.GetProperty("page").GetInt32());
        Assert.Equal(20, all.GetProperty("pageSize").GetInt32());
        var ids = all.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetGuid()).ToList();
        Assert.Equal([failed, newer, older], ids);
        var counts = all.GetProperty("statusCounts");
        Assert.Equal(2, counts.GetProperty("queued").GetInt32());
        Assert.Equal(1, counts.GetProperty("failed").GetInt32());
        Assert.Equal(0, counts.GetProperty("sent").GetInt32());

        var onlyFailed = await ReadJsonAsync(await admin.GetAsync($"/api/emails?correlationId={correlation}&status=failed"));
        Assert.Equal(1, onlyFailed.GetProperty("totalCount").GetInt32());
        Assert.Equal(failed, onlyFailed.GetProperty("items")[0].GetProperty("id").GetGuid());
        Assert.Equal("smtp.rejected", onlyFailed.GetProperty("items")[0].GetProperty("lastErrorCode").GetString());
        // The counts ignore the status filter, so the tabs keep their numbers.
        Assert.Equal(2, onlyFailed.GetProperty("statusCounts").GetProperty("queued").GetInt32());

        var paged = await ReadJsonAsync(await admin.GetAsync($"/api/emails?correlationId={correlation}&pageSize=2&page=2"));
        Assert.Equal(older, Assert.Single(paged.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task The_log_can_be_searched_by_recipient()
    {
        var correlation = UniqueCorrelation();
        var recipient = $"dilani-{Guid.NewGuid():N}@example.lk";
        var admin = Admin();
        await SendAsync(admin, correlation);
        var response = await admin.PostAsJsonAsync("/api/emails", new
        {
            to = new[] { new { email = recipient } },
            subject = "Invoice",
            textBody = "Your invoice.",
            correlationId = correlation,
        });
        var wanted = (await ReadJsonAsync(response)).GetProperty("emailLogId").GetGuid();

        var list = await ReadJsonAsync(await admin.GetAsync($"/api/emails?recipient={Uri.EscapeDataString(recipient[..14])}"));

        Assert.Equal(wanted, Assert.Single(list.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid());
    }

    [Theory]
    [InlineData("status=lost")]
    [InlineData("page=0")]
    [InlineData("pageSize=101")]
    [InlineData("from=2026-12-24T10:00:00Z&to=2026-12-23T10:00:00Z")]
    public async Task An_invalid_list_query_is_rejected(string query)
    {
        var response = await Admin().GetAsync($"/api/emails?{query}");

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "validation_failed");
    }

    [Fact]
    public async Task An_unknown_email_is_not_found()
    {
        var admin = Admin();
        var id = Guid.NewGuid();

        await AssertProblemAsync(await admin.GetAsync($"/api/emails/{id}"), HttpStatusCode.NotFound, "email.not_found");
        await AssertProblemAsync(await admin.PostAsync($"/api/emails/{id}/retry", null), HttpStatusCode.NotFound, "email.not_found");
        await AssertProblemAsync(await admin.PostAsync($"/api/emails/{id}/cancel", null), HttpStatusCode.NotFound, "email.not_found");
    }

    [Fact]
    public async Task A_redacted_body_is_never_returned()
    {
        var admin = Admin();
        var response = await admin.PostAsJsonAsync("/api/emails", new
        {
            to = new[] { new { email = "kasun@example.lk" } },
            subject = "Reset your password",
            textBody = "Your reset code is 123456.",
            redactBodyInLog = true,
            correlationId = UniqueCorrelation(),
        });

        var detail = await GetAsync(admin, (await ReadJsonAsync(response)).GetProperty("emailLogId").GetGuid());

        Assert.True(detail.GetProperty("isBodyRedacted").GetBoolean());
        Assert.Equal(JsonValueKindNull, detail.GetProperty("textBody").ValueKind);
        Assert.Equal(JsonValueKindNull, detail.GetProperty("htmlBody").ValueKind);
    }

    // ---- Retry and cancel ---------------------------------------------------------------------------------

    [Fact]
    public async Task A_queued_email_can_be_cancelled_once_and_then_retried()
    {
        var admin = Admin();
        var id = await SendAsync(admin, UniqueCorrelation());

        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync($"/api/emails/{id}/cancel", null)).StatusCode);
        Assert.Equal("cancelled", (await GetAsync(admin, id)).GetProperty("status").GetString());
        await AssertProblemAsync(await admin.PostAsync($"/api/emails/{id}/cancel", null),
            HttpStatusCode.Conflict, "email.cannot_cancel");

        var retry = await admin.PostAsync($"/api/emails/{id}/retry", null);

        Assert.Equal(HttpStatusCode.Accepted, retry.StatusCode);
        Assert.Equal("queued", (await ReadJsonAsync(retry)).GetProperty("status").GetString());
    }

    [Fact]
    public async Task A_queued_email_cannot_be_retried()
    {
        var admin = Admin();
        var id = await SendAsync(admin, UniqueCorrelation());

        await AssertProblemAsync(await admin.PostAsync($"/api/emails/{id}/retry", null),
            HttpStatusCode.Conflict, "email.cannot_retry");
    }

    [Fact]
    public async Task A_failed_email_can_be_retried_but_not_cancelled()
    {
        var admin = Admin();
        var id = await SaveFailedEmailAsync(factory, UniqueCorrelation());

        await AssertProblemAsync(await admin.PostAsync($"/api/emails/{id}/cancel", null),
            HttpStatusCode.Conflict, "email.cannot_cancel");

        var retry = await admin.PostAsync($"/api/emails/{id}/retry", null);

        Assert.Equal(HttpStatusCode.Accepted, retry.StatusCode);
        var detail = await ReadJsonAsync(retry);
        Assert.Equal("queued", detail.GetProperty("status").GetString());
        Assert.Equal($"/api/emails/{id}", retry.Headers.Location?.OriginalString);
    }

    // ---- Delivery through the Pickup transport -----------------------------------------------------------

    [Fact]
    public async Task The_worker_delivers_a_queued_email_with_its_attachment_as_an_eml_file()
    {
        var correlation = UniqueCorrelation();
        var admin = Admin();
        object[] attachments =
        [
            new { fileName = "delivery-note.txt", contentType = "text/plain", contentBase64 = Convert.ToBase64String("Signed by K. Perera"u8.ToArray()) },
        ];
        var id = await SendAsync(admin, correlation, attachments);

        await DispatchDueAsync(factory);

        var detail = await GetAsync(admin, id);
        Assert.Equal("sent", detail.GetProperty("status").GetString());
        Assert.Equal(1, detail.GetProperty("attemptCount").GetInt32());
        Assert.NotEqual(JsonValueKindNull, detail.GetProperty("sentAt").ValueKind);
        Assert.NotEqual(JsonValueKindNull, detail.GetProperty("providerMessageId").ValueKind);

        var file = FindPickupFile(factory, correlation);
        Assert.NotNull(file);
        var eml = await File.ReadAllTextAsync(file);
        Assert.Contains("kasun@example.lk", eml);
        Assert.Contains("delivery-note.txt", eml);

        // A sent email is finished: it can be neither cancelled nor retried.
        await AssertProblemAsync(await admin.PostAsync($"/api/emails/{id}/cancel", null),
            HttpStatusCode.Conflict, "email.cannot_cancel");
        await AssertProblemAsync(await admin.PostAsync($"/api/emails/{id}/retry", null),
            HttpStatusCode.Conflict, "email.cannot_retry");
    }

    [Fact]
    public async Task A_cancelled_email_is_never_delivered()
    {
        var correlation = UniqueCorrelation();
        var admin = Admin();
        var id = await SendAsync(admin, correlation);
        await admin.PostAsync($"/api/emails/{id}/cancel", null);

        await DispatchDueAsync(factory);

        Assert.Equal("cancelled", (await GetAsync(admin, id)).GetProperty("status").GetString());
        Assert.Null(FindPickupFile(factory, correlation));
    }

    [Fact]
    public async Task A_redacted_email_is_delivered_with_its_body_while_the_log_keeps_it_hidden()
    {
        var correlation = UniqueCorrelation();
        var admin = Admin();
        var response = await admin.PostAsJsonAsync("/api/emails", new
        {
            to = new[] { new { email = "kasun@example.lk" } },
            subject = $"Reset {correlation}",
            textBody = "Your reset code is 482913.",
            redactBodyInLog = true,
            correlationId = correlation,
        });
        var id = (await ReadJsonAsync(response)).GetProperty("emailLogId").GetGuid();

        await DispatchDueAsync(factory);

        var detail = await GetAsync(admin, id);
        Assert.Equal("sent", detail.GetProperty("status").GetString());
        Assert.Equal(JsonValueKindNull, detail.GetProperty("textBody").ValueKind);
        var file = FindPickupFile(factory, correlation);
        Assert.NotNull(file);
        Assert.Contains("482913", await File.ReadAllTextAsync(file));
    }

    [Fact]
    public async Task A_test_email_is_queued_and_delivered()
    {
        var admin = Admin();
        var subject = $"Transport check {UniqueCorrelation()}";

        var response = await admin.PostAsJsonAsync("/api/emails/test", new { to = "admin@example.lk", subject });

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var id = (await ReadJsonAsync(response)).GetProperty("emailLogId").GetGuid();
        await DispatchDueAsync(factory);
        var detail = await GetAsync(admin, id);
        Assert.Equal("sent", detail.GetProperty("status").GetString());
        Assert.Equal("DiagnosticTest", detail.GetProperty("correlationType").GetString());
        Assert.Equal("This is a diagnostic test email from FleetSync.", detail.GetProperty("textBody").GetString());
        Assert.NotNull(FindPickupFile(factory, subject));
    }

    [Fact]
    public async Task A_test_email_needs_a_valid_address()
    {
        var response = await Admin().PostAsJsonAsync("/api/emails/test", new { to = "not-an-email" });

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "validation_failed");
    }

    private const System.Text.Json.JsonValueKind JsonValueKindNull = System.Text.Json.JsonValueKind.Null;

    private static ByteArrayContent FilePart(string fileName, string contentType, byte[] bytes)
    {
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        return content;
    }
}
