using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace FleetSync.Modules.Notifications.Infrastructure.Push;

/// <summary>Sends pushes; returns the tokens Expo says are no longer registered. Never throws for delivery problems.</summary>
internal interface IExpoPushClient
{
    Task<IReadOnlyList<string>> SendAsync(IReadOnlyList<ExpoPushMessage> messages, CancellationToken cancellationToken);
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
/// Expo push service client (typed HttpClient). At most <see cref="MaxBatchSize"/> messages per request, as Expo requires.
/// shortcut: push tickets only; Expo receipts (checked ~15 min later, can also report DeviceNotRegistered) are left for KAN-350/351.
/// </summary>
internal sealed partial class ExpoPushClient(HttpClient http, IOptions<PushOptions> options, ILogger<ExpoPushClient> logger) : IExpoPushClient
{
    public const int MaxBatchSize = 100;

    public static readonly Uri SendUri = new("https://exp.host/--/api/v2/push/send");

    private static readonly JsonSerializerOptions Json = new(JsonSerializerOptions.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public async Task<IReadOnlyList<string>> SendAsync(IReadOnlyList<ExpoPushMessage> messages, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        if (!settings.Enabled)
        {
            LogDisabled(messages.Count);
            return [];
        }

        var notRegistered = new List<string>();
        foreach (var batch in messages.Chunk(MaxBatchSize))
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, SendUri) { Content = JsonContent.Create(batch, options: Json) };
                if (!string.IsNullOrWhiteSpace(settings.ExpoAccessToken))
                {
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings.ExpoAccessToken);
                }

                using var response = await http.SendAsync(request, cancellationToken);
                if (!response.IsSuccessStatusCode)
                {
                    LogRequestFailed((int)response.StatusCode, batch.Length);
                    continue;
                }

                var tickets = (await response.Content.ReadFromJsonAsync<ExpoSendResponse>(Json, cancellationToken))?.Data ?? [];

                // Tickets come back in the order the messages were sent.
                for (var i = 0; i < Math.Min(tickets.Count, batch.Length); i++)
                {
                    if (tickets[i].Status != "error")
                    {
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
            // A timeout is a TaskCanceledException too; only our own cancellation (shutdown) stops the loop.
            catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                LogBatchFailed(exception, batch.Length);
            }
        }

        return notRegistered;
    }

    private sealed record ExpoSendResponse(List<ExpoTicket>? Data);

    private sealed record ExpoTicket(string? Status, ExpoTicketDetails? Details);

    private sealed record ExpoTicketDetails(string? Error);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Push disabled (Push:Enabled = false): {Count} push(es) not sent.")]
    private partial void LogDisabled(int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Expo push request failed with HTTP {StatusCode}; {Count} push(es) not sent.")]
    private partial void LogRequestFailed(int statusCode, int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Expo rejected a push: {Error}.")]
    private partial void LogTicketError(string error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Expo push request failed; {Count} push(es) not sent.")]
    private partial void LogBatchFailed(Exception exception, int count);
}
