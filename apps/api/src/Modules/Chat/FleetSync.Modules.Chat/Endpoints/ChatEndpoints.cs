using System.Security.Claims;
using FleetSync.Modules.Chat.Application;
using FleetSync.Modules.Chat.Application.Messages;
using FleetSync.Modules.Chat.Application.Rooms;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace FleetSync.Modules.Chat.Endpoints;

internal static class ChatPolicies
{
    /// <summary>
    /// The four roles that chat (plan §4); owner and fleet-administrator get 403.
    /// shortcut: module-local until Auth adds the shared "any chat user" policy (plan §10 #4); then use that one.
    /// </summary>
    public const string ChatUser = "RequireChatUser";

    public static readonly string[] Roles = ["coordinator", "customer", "driver", "mechanic"];
}

/// <summary>REST routes under /api/chat (chat-module-plan.md §4). Live updates come from the hub (Application/Realtime).</summary>
internal static class ChatEndpoints
{
    private const string Thread = "/rooms/{orderNumber}/threads/{participantId:guid}";

    public static void MapChatRoutes(this RouteGroupBuilder group)
    {
        group.MapGet("/rooms", ListRoomsAsync)
            .WithSummary("Your chat rooms, one per order, latest activity first")
            .WithDescription("search matches order number, trip number, customer name and route. pageSize default 20, max 100.");

        group.MapGet("/rooms/{orderNumber}", GetRoomAsync)
            .WithSummary("One room (e.g. opened from a notification)");

        group.MapGet("/rooms/{orderNumber}/participants", ListParticipantsAsync)
            .WithSummary("The people you may message in this room");

        group.MapGet(Thread + "/messages", ListMessagesAsync)
            .WithSummary("A thread's messages, oldest first")
            .WithDescription("Pass before = the oldest message id you have to load the page before it.");

        group.MapPost(Thread + "/messages", SendAsync)
            .WithSummary("Send a message")
            .WithDescription("201 when stored; 200 with the stored message when clientMessageId was already used (safe retry).");

        group.MapPost(Thread + "/seen", MarkSeenAsync)
            .WithSummary("Mark this person's messages to you as seen");
    }

    private static async Task<Ok<ChatRoomPage>> ListRoomsAsync(
        ClaimsPrincipal user, ChatService chat, CancellationToken cancellationToken, string? search = null, int page = 1, int pageSize = 20) =>
        TypedResults.Ok(await chat.ListRoomsAsync(user.GetUserId(), search, page, pageSize, cancellationToken));

    private static async Task<Results<Ok<ChatRoomResponse>, ProblemHttpResult>> GetRoomAsync(
        string orderNumber, ClaimsPrincipal user, ChatService chat, CancellationToken cancellationToken)
    {
        var result = await chat.GetRoomAsync(user.GetUserId(), orderNumber, cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error.ToProblem();
    }

    private static async Task<Results<Ok<IReadOnlyList<ChatParticipantResponse>>, ProblemHttpResult>> ListParticipantsAsync(
        string orderNumber, ClaimsPrincipal user, ChatService chat, CancellationToken cancellationToken)
    {
        var result = await chat.ListParticipantsAsync(user.GetUserId(), orderNumber, cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error.ToProblem();
    }

    private static async Task<Results<Ok<ChatMessagePage>, ProblemHttpResult>> ListMessagesAsync(
        string orderNumber, Guid participantId, ClaimsPrincipal user, ChatService chat, CancellationToken cancellationToken,
        Guid? before = null, int pageSize = 20)
    {
        var result = await chat.ListMessagesAsync(user.GetUserId(), orderNumber, participantId, before, pageSize, cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error.ToProblem();
    }

    private static async Task<Results<Created<ChatMessageResponse>, Ok<ChatMessageResponse>, ProblemHttpResult>> SendAsync(
        string orderNumber, Guid participantId, SendChatMessageRequest request, ClaimsPrincipal user, ChatService chat,
        CancellationToken cancellationToken)
    {
        var result = await chat.SendAsync(user.GetUserId(), orderNumber, participantId, request, cancellationToken);
        if (!result.IsSuccess)
        {
            return result.Error.ToProblem();
        }

        var (message, created) = result.Value;
        return created ? TypedResults.Created((string?)null, message) : TypedResults.Ok(message);
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> MarkSeenAsync(
        string orderNumber, Guid participantId, ClaimsPrincipal user, ChatService chat, CancellationToken cancellationToken)
    {
        var result = await chat.MarkSeenAsync(user.GetUserId(), orderNumber, participantId, cancellationToken);
        return result.IsSuccess ? TypedResults.NoContent() : result.Error.ToProblem();
    }
}

internal static class EndpointHelpers
{
    // shortcut: third copy (Auth, Notifications, Chat); move GetUserId to the shared kernel with Auth's owner.
    /// <summary>The signed-in user's id (the JWT "sub" claim; the host keeps claim names as issued).</summary>
    public static Guid GetUserId(this ClaimsPrincipal user) =>
        Guid.Parse(user.FindFirstValue("sub")
                   ?? throw new InvalidOperationException("The access token has no subject claim."));

    /// <summary>RFC 9457 problem with a stable "errorCode"; validation errors also carry "errors" per field, like Auth's.</summary>
    public static ProblemHttpResult ToProblem(this ChatError error)
    {
        var extensions = new Dictionary<string, object?> { ["errorCode"] = error.Code };
        if (error.FieldErrors is not null)
        {
            extensions["errors"] = error.FieldErrors;
        }

        return TypedResults.Problem(error.Detail, statusCode: error.StatusCode, title: error.Title, extensions: extensions);
    }
}
