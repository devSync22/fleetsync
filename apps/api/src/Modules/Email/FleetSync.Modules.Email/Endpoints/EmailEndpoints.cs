using System.Security.Claims;
using System.Text.Json;
using FleetSync.Modules.Email.Application;
using FleetSync.Modules.Email.Application.Logs;
using FleetSync.Modules.Email.Application.Sending;
using FleetSync.Modules.Email.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;

namespace FleetSync.Modules.Email.Endpoints;

/// <summary>REST routes under /api/emails (docs/design/email-module-plan.md §8).</summary>
internal static class EmailEndpoints
{
    /// <summary>Allows up to 10 MiB total attachments plus metadata/multipart framing so validator returns 400 cleanly.</summary>
    private const long MaxSendRequestBytes = 16 * 1024 * 1024;

    public static void MapEmailRoutes(this RouteGroupBuilder group)
    {
        group.MapGet("/", ListAsync)
            .WithName("ListEmails")
            .WithSummary("List email delivery logs, newest first, with status counts")
            .WithValidation<EmailLogListQuery>();

        group.MapGet("/{id:guid}", GetByIdAsync)
            .WithName("GetEmail")
            .WithSummary("Get email delivery log details (redacted bodies stay null)")
            .Produces<EmailLogDetailResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/", SendAsync)
            .WithName("SendEmail")
            .WithSummary("Queue a transactional email (JSON body, or multipart/form-data with metadata JSON + attachments)")
            .Accepts<SendEmailHttpRequest>("application/json", "multipart/form-data")
            .Produces<EmailSendResult>(StatusCodes.Status202Accepted)
            .ProducesValidationProblem()
            .WithMetadata(new RequestSizeLimitAttribute(MaxSendRequestBytes))
            // Bearer-token API: no cookie auth, so no cross-site form posts to guard against (same as DriverTripEndpoints).
            .DisableAntiforgery();

        group.MapPost("/{id:guid}/retry", RetryAsync)
            .WithName("RetryEmail")
            .WithSummary("Manually re-queue a failed or cancelled email")
            .Produces<EmailLogDetailResponse>(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/{id:guid}/cancel", CancelAsync)
            .WithName("CancelEmail")
            .WithSummary("Cancel a queued or retrying email before dispatch")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/test", SendTestAsync)
            .WithName("SendTestEmail")
            .WithSummary("Queue a diagnostic test email to verify email transport configuration")
            .WithValidation<SendTestEmailRequest>()
            .Produces<EmailSendResult>(StatusCodes.Status202Accepted);
    }

    private static async Task<Ok<EmailLogPage>> ListAsync(
        [AsParameters] EmailLogListQuery query,
        EmailLogService logs,
        CancellationToken cancellationToken) =>
        TypedResults.Ok(await logs.ListAsync(query, cancellationToken));

    private static async Task<Results<Ok<EmailLogDetailResponse>, ProblemHttpResult>> GetByIdAsync(
        Guid id,
        EmailLogService logs,
        CancellationToken cancellationToken)
    {
        var result = await logs.GetByIdAsync(id, cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error.ToProblem();
    }

    private static async Task<Results<Accepted<EmailSendResult>, ValidationProblem, ProblemHttpResult>> SendAsync(
        HttpRequest httpRequest,
        ClaimsPrincipal user,
        EmailService emailService,
        IOptions<EmailOptions> options,
        CancellationToken cancellationToken)
    {
        var (messageRequest, parseError) = await ParseSendRequestAsync(
            httpRequest,
            user.GetUserId(),
            options.Value.Limits,
            cancellationToken);

        if (parseError is not null)
        {
            return parseError;
        }

        var result = await emailService.EnqueueAsync(messageRequest!, cancellationToken);
        return result.IsSuccess
            ? TypedResults.Accepted($"/api/emails/{result.Value.EmailLogId}", result.Value)
            : result.Error.ToProblem();
    }

    private static async Task<Results<Accepted<EmailSendResult>, ProblemHttpResult>> SendTestAsync(
        SendTestEmailRequest request,
        ClaimsPrincipal user,
        EmailService emailService,
        CancellationToken cancellationToken)
    {
        var messageRequest = new EmailMessageRequest(
            To: [new EmailRecipient(request.To!.Trim())],
            Subject: string.IsNullOrWhiteSpace(request.Subject) ? "FleetSync email delivery test" : request.Subject.Trim(),
            TextBody: string.IsNullOrWhiteSpace(request.Body)
                ? "This is a diagnostic test email from FleetSync."
                : request.Body,
            SourceModule: "Email",
            CorrelationType: "DiagnosticTest",
            RequestedByUserId: user.GetUserId());

        var result = await emailService.EnqueueAsync(messageRequest, cancellationToken);
        return result.IsSuccess
            ? TypedResults.Accepted($"/api/emails/{result.Value.EmailLogId}", result.Value)
            : result.Error.ToProblem();
    }

    private static async Task<Results<Accepted<EmailLogDetailResponse>, ProblemHttpResult>> RetryAsync(
        Guid id,
        EmailLogService logs,
        CancellationToken cancellationToken)
    {
        var result = await logs.RetryAsync(id, cancellationToken);
        return result.IsSuccess
            ? TypedResults.Accepted($"/api/emails/{id}", result.Value)
            : result.Error.ToProblem();
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> CancelAsync(
        Guid id,
        EmailLogService logs,
        CancellationToken cancellationToken)
    {
        var result = await logs.CancelAsync(id, cancellationToken);
        return result.IsSuccess ? TypedResults.NoContent() : result.Error.ToProblem();
    }

    private static async Task<(EmailMessageRequest? Request, ValidationProblem? Error)> ParseSendRequestAsync(
        HttpRequest httpRequest,
        Guid userId,
        EmailLimitOptions limits,
        CancellationToken cancellationToken)
    {
        SendEmailHttpRequest? payload;
        var attachments = new List<EmailAttachmentInput>();

        if (httpRequest.HasFormContentType)
        {
            var form = await httpRequest.ReadFormAsync(cancellationToken);
            var metadataJson = form["metadata"].FirstOrDefault();

            if (!string.IsNullOrWhiteSpace(metadataJson))
            {
                try
                {
                    payload = JsonSerializer.Deserialize<SendEmailHttpRequest>(metadataJson, JsonSerializerOptions.Web);
                }
                catch (JsonException)
                {
                    return (null, EndpointHelpers.ToValidationProblem(new Dictionary<string, string[]>
                    {
                        ["metadata"] = ["The metadata field must contain valid JSON."],
                    }));
                }
            }
            else
            {
                var toValues = form["to"]
                    .Where(v => !string.IsNullOrWhiteSpace(v))
                    .Select(v => new EmailRecipient(v!.Trim()))
                    .ToList();

                payload = new SendEmailHttpRequest(
                    To: toValues,
                    Subject: form["subject"].FirstOrDefault(),
                    TextBody: form["textBody"].FirstOrDefault(),
                    HtmlBody: form["htmlBody"].FirstOrDefault(),
                    TemplateKey: form["templateKey"].FirstOrDefault(),
                    ReplyTo: form["replyTo"].FirstOrDefault(),
                    SourceModule: form["sourceModule"].FirstOrDefault(),
                    CorrelationType: form["correlationType"].FirstOrDefault(),
                    CorrelationId: form["correlationId"].FirstOrDefault(),
                    IdempotencyKey: form["idempotencyKey"].FirstOrDefault());
            }

            if (payload is null)
            {
                return (null, EndpointHelpers.ToValidationProblem(new Dictionary<string, string[]>
                {
                    ["metadata"] = ["Request metadata is required."],
                }));
            }

            if (form.Files.Count > limits.MaxAttachmentsPerMessage)
            {
                return (null, EndpointHelpers.ToValidationProblem(new Dictionary<string, string[]>
                {
                    ["attachments"] = [$"At most {limits.MaxAttachmentsPerMessage} attachments are allowed per email."],
                }));
            }

            foreach (var file in form.Files)
            {
                if (file.Length <= 0 || file.Length > limits.MaxAttachmentSizeBytes)
                {
                    return (null, EndpointHelpers.ToValidationProblem(new Dictionary<string, string[]>
                    {
                        ["attachments"] = [$"Each attachment must be between 1 and {limits.MaxAttachmentSizeBytes} bytes."],
                    }));
                }

                await using var ms = new MemoryStream((int)file.Length);
                await file.CopyToAsync(ms, cancellationToken);
                var contentType = string.IsNullOrWhiteSpace(file.ContentType)
                    ? "application/octet-stream"
                    : file.ContentType;

                attachments.Add(new EmailAttachmentInput(file.FileName, contentType, ms.ToArray()));
            }
        }
        else if (httpRequest.HasJsonContentType())
        {
            try
            {
                payload = await httpRequest.ReadFromJsonAsync<SendEmailHttpRequest>(cancellationToken);
            }
            catch (JsonException)
            {
                return (null, EndpointHelpers.ToValidationProblem(new Dictionary<string, string[]>
                {
                    ["request"] = ["Request body must be valid JSON."],
                }));
            }

            if (payload is null)
            {
                return (null, EndpointHelpers.ToValidationProblem(new Dictionary<string, string[]>
                {
                    ["request"] = ["Request body is required."],
                }));
            }
        }
        else
        {
            return (null, EndpointHelpers.ToValidationProblem(new Dictionary<string, string[]>
            {
                ["contentType"] = ["Send application/json or multipart/form-data."],
            }));
        }

        if (payload.Attachments is { Count: > 0 })
        {
            for (var i = 0; i < payload.Attachments.Count; i++)
            {
                var item = payload.Attachments[i];
                byte[] bytes;
                try
                {
                    bytes = string.IsNullOrWhiteSpace(item.ContentBase64)
                        ? []
                        : Convert.FromBase64String(item.ContentBase64);
                }
                catch (FormatException)
                {
                    return (null, EndpointHelpers.ToValidationProblem(new Dictionary<string, string[]>
                    {
                        [$"attachments[{i}].contentBase64"] = ["Attachment contentBase64 must be valid base64."],
                    }));
                }

                attachments.Add(new EmailAttachmentInput(item.FileName, item.ContentType, bytes));
            }
        }

        var messageRequest = new EmailMessageRequest(
            To: payload.To ?? [],
            Subject: payload.Subject,
            TextBody: payload.TextBody,
            HtmlBody: payload.HtmlBody,
            Cc: payload.Cc,
            Bcc: payload.Bcc,
            Attachments: attachments.Count > 0 ? attachments : null,
            TemplateKey: payload.TemplateKey,
            TemplateVariables: payload.TemplateVariables,
            ReplyTo: payload.ReplyTo,
            SourceModule: string.IsNullOrWhiteSpace(payload.SourceModule) ? "Email" : payload.SourceModule,
            CorrelationType: payload.CorrelationType,
            CorrelationId: payload.CorrelationId,
            RequestedByUserId: userId,
            IdempotencyKey: payload.IdempotencyKey,
            RedactBodyInLog: payload.RedactBodyInLog);

        return (messageRequest, null);
    }
}
