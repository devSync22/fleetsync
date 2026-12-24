using FleetSync.Modules.Payments.Application.Notify;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;

namespace FleetSync.Modules.Payments.Endpoints;

/// <summary>
/// PayHere's server-to-server notify (plan §4.2). Anonymous: PayHere doesn't sign in; the md5sig check, the amount and
/// currency check and a rate limit protect it. Answers 400 only when the form can't be read or a signed field is
/// missing; every other call gets 200, including rejected ones, which are recorded and logged and change nothing.
/// </summary>
internal static partial class PayHereNotifyEndpoints
{
    public static void MapPayHereNotifyEndpoint(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost(PaymentsModule.NotifyRoute, NotifyAsync)
            .WithTags("PayHere")
            .WithName("PayHereNotify")
            .WithSummary("PayHere notify (form-encoded, md5sig): applies the payment result; not for browsers")
            .AllowAnonymous()
            .DisableAntiforgery()
            .RequireRateLimiting(PaymentsModule.NotifyRateLimit)
            // No .Accepts(...): routing would treat it as a content-type constraint, and a non-form request would then
            // match no endpoint and get the fallback policy's 401 instead of this handler's 400.
            .WithDescription("Body: application/x-www-form-urlencoded as posted by PayHere (merchant_id, order_id, payment_id, " +
                             "payhere_amount, payhere_currency, status_code, md5sig, method, status_message, card_no).")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status400BadRequest);
    }

    private static async Task<Results<Ok, BadRequest>> NotifyAsync(
        HttpRequest request,
        NotifyService notify,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var logger = loggers.CreateLogger(typeof(PayHereNotifyEndpoints).FullName!);

        IFormCollection form;
        try
        {
            if (!request.HasFormContentType)
            {
                LogUnreadable(logger, "not a form");
                return TypedResults.BadRequest();
            }

            form = await request.ReadFormAsync(cancellationToken);
        }
        catch (InvalidDataException)
        {
            LogUnreadable(logger, "malformed form");
            return TypedResults.BadRequest();
        }

        if (NotifyForm.From(form) is not { } fields)
        {
            LogUnreadable(logger, "a signed field is missing");
            return TypedResults.BadRequest();
        }

        await notify.HandleAsync(fields, cancellationToken);
        return TypedResults.Ok();
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "PayHere notify refused with 400: {Problem}.")]
    private static partial void LogUnreadable(ILogger logger, string problem);
}
