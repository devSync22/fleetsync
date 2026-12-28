using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace FleetSync.Modules.Notifications.Infrastructure.Push;

/// <summary>Talks to Expo's push service. Never throws for delivery problems.</summary>
internal interface IExpoPushClient
{
    /// <summary>Sends pushes: returns the tokens Expo already says are not registered, and a ticket per accepted push.</summary>
    Task<ExpoSendResult> SendAsync(IReadOnlyList<ExpoPushMessage> messages, CancellationToken cancellationToken);

    /// <summary>Reads the receipts of earlier tickets; returns the ticket ids whose receipt is DeviceNotRegistered.</summary>
    Task<IReadOnlyList<string>> GetNotRegisteredReceiptsAsync(IReadOnlyList<string> ticketIds, CancellationToken cancellationToken);
}

/// <summary>An accepted push: Expo's ticket id and the phone it went to, so a later receipt can name the phone.</summary>
internal sealed record PushTicket(string Id, string Token);

internal sealed record ExpoSendResult(IReadOnlyList<string> NotRegistered, IReadOnlyList<PushTicket> Tickets)
{
    public static readonly ExpoSendResult None = new([], []);
}

/// <summary>One push to one phone, as Expo's send API expects it. Data carries the ids the app opens (plan §5).</summary>
internal sealed record ExpoPushMessage(string To, string Title, string Body, IReadOnlyDictionary<string, object?> Data)
{
    public string Sound => "default";

    public static ExpoPushMessage For(PushMessage message, string token)
    {
        // Same ids as the in-app notification, without nulls, plus what the app needs to route the tap.
        var data = new Dictionary<string, object?>
        {
            ["notificationId"] = message.NotificationId,
            ["type"] = JsonNamingPolicy.KebabCaseLower.ConvertName(message.Type.ToString()),
            ["userId"] = message.UserId,
        };
        foreach (var field in JsonSerializer.SerializeToElement(message.Data, JsonSerializerOptions.Web).EnumerateObject())
        {
            if (field.Value.ValueKind != JsonValueKind.Null)
            {
                data[field.Name] = field.Value;
            }
        }

        return new ExpoPushMessage(token, message.Title, message.Body, data);
    }
}

/// <summary>
/// Expo push service client (typed HttpClient). At most <see cref="MaxBatchSize"/> messages and
/// <see cref="MaxReceiptBatchSize"/> receipt ids per request, as Expo requires. Receipts are read by <see cref="PushReceiptChecker"/>.
/// </summary>
internal sealed partial class ExpoPushClient(HttpClient http, IOptions<PushOptions> options, ILogger<ExpoPushClient> logger) : IExpoPushClient
{
    public const int MaxBatchSize = 100;

    public const int MaxReceiptBatchSize = 1000;

    public static readonly Uri SendUri = new("https://exp.host/--/api/v2/push/send");

    public static readonly Uri ReceiptsUri = new("https://exp.host/--/api/v2/push/getReceipts");

    private static readonly JsonSerializerOptions Json = new(JsonSerializerOptions.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public async Task<ExpoSendResult> SendAsync(IReadOnlyList<ExpoPushMessage> messages, CancellationToken cancellationToken)
    {
        if (!options.Value.Enabled)
        {
            LogDisabled(messages.Count);
            return ExpoSendResult.None;
        }

        var notRegistered = new List<string>();
        var accepted = new List<PushTicket>();
        foreach (var batch in messages.Chunk(MaxBatchSize))
        {
            var tickets = (await PostAsync<ExpoSendResponse>(SendUri, batch, batch.Length, cancellationToken))?.Data ?? [];

            // Tickets come back in the order the messages were sent.
            for (var i = 0; i < Math.Min(tickets.Count, batch.Length); i++)
            {
                if (tickets[i].Status != "error")
                {
                    if (tickets[i].Id is { } id)
                    {
                        accepted.Add(new PushTicket(id, batch[i].To));
                    }

                    continue;
                }

                // Only the error code is logged: Expo's message text contains the token.
                var error = tickets[i].Details?.Error;
                if (error == "DeviceNotRegistered")
                {
                    notRegistered.Add(batch[i].To);
                }
                else
                {
                    LogTicketError(error ?? "unknown");
                }
            }
        }

        return new ExpoSendResult(notRegistered, accepted);
    }

    public async Task<IReadOnlyList<string>> GetNotRegisteredReceiptsAsync(IReadOnlyList<string> ticketIds, CancellationToken cancellationToken)
    {
        if (!options.Value.Enabled)
        {
            return [];
        }

        var notRegistered = new List<string>();
        foreach (var batch in ticketIds.Chunk(MaxReceiptBatchSize))
        {
            // A receipt not ready yet is simply missing from "data"; it is not asked for again (best effort).
            var receipts = (await PostAsync<ExpoReceiptsResponse>(ReceiptsUri, new { ids = batch }, batch.Length, cancellationToken))?.Data ?? [];
            foreach (var (id, receipt) in receipts)
            {
                if (receipt.Status != "error")
                {
                    continue;
                }

                if (receipt.Details?.Error == "DeviceNotRegistered")
                {
                    notRegistered.Add(id);
                }
                else
                {
                    LogTicketError(receipt.Details?.Error ?? "unknown");
                }
            }
        }

        return notRegistered;
    }

    /// <summary>One Expo request; null (logged) when it fails, so the caller carries on with the next batch.</summary>
    private async Task<T?> PostAsync<T>(Uri uri, object body, int count, CancellationToken cancellationToken)
        where T : class
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, uri) { Content = JsonContent.Create(body, options: Json) };
            if (!string.IsNullOrWhiteSpace(options.Value.ExpoAccessToken))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.Value.ExpoAccessToken);
            }

            using var response = await http.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                LogRequestFailed((int)response.StatusCode, count);
                return null;
            }

            return await response.Content.ReadFromJsonAsync<T>(Json, cancellationToken);
        }
        // A timeout is a TaskCanceledException too; only our own cancellation (shutdown) stops the caller.
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            LogBatchFailed(exception, count);
            return null;
        }
    }

    private sealed record ExpoSendResponse(List<ExpoTicket>? Data);

    private sealed record ExpoReceiptsResponse(Dictionary<string, ExpoTicket>? Data);

    /// <summary>A push ticket (with <see cref="Id"/>) or a receipt (same shape, no id).</summary>
    private sealed record ExpoTicket(string? Status, string? Id, ExpoTicketDetails? Details);

    private sealed record ExpoTicketDetails(string? Error);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Push disabled (Push:Enabled = false): {Count} push(es) not sent.")]
    private partial void LogDisabled(int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Expo request failed with HTTP {StatusCode} ({Count} push(es) or receipt(s)).")]
    private partial void LogRequestFailed(int statusCode, int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Expo rejected a push: {Error}.")]
    private partial void LogTicketError(string error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Expo request failed ({Count} push(es) or receipt(s)).")]
    private partial void LogBatchFailed(Exception exception, int count);
}
