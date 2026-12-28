using System.Diagnostics.CodeAnalysis;

namespace FleetSync.Modules.Chat.Application;

/// <summary>
/// An expected failure, returned instead of thrown; the endpoints turn it into Problem Details with "errorCode"
/// (chat-module-plan.md §6). <see cref="FieldErrors"/> set = a 400 validation problem.
/// </summary>
internal sealed record ChatError(
    string Code,
    int StatusCode,
    string Title,
    string Detail,
    IReadOnlyDictionary<string, string[]>? FieldErrors = null);

internal static class ChatErrors
{
    /// <summary>Unknown order, or the user isn't on it: 404, so nobody can learn which orders exist.</summary>
    public static readonly ChatError RoomNotFound = new(
        "chat.room_not_found", 404, "Chat not found", "This chat doesn't exist or you're not part of this order.");

    public static readonly ChatError ParticipantNotAllowed = new(
        "chat.participant_not_allowed", 403, "You can't message this person", "This person isn't someone you can chat with on this order.");

    public static readonly ChatError NoCoordinator = new(
        "chat.no_coordinator", 409, "No coordinator yet", "A coordinator hasn't been assigned to this order yet. You can chat once they have.");

    public static readonly ChatError RoomClosed = new(
        "chat.room_closed", 409, "Chat is closed", "This order is finished, so the chat is read-only.");

    public static ChatError Validation(string field, string message) => new(
        "validation_failed", 400, "Some fields need attention", message, new Dictionary<string, string[]> { [field] = [message] });
}

/// <summary>A value on success, or a <see cref="ChatError"/>.</summary>
internal readonly struct ChatResult<T>
{
    private ChatResult(T? value, ChatError? error)
    {
        Value = value;
        Error = error;
    }

    public T? Value { get; }

    public ChatError? Error { get; }

    [MemberNotNullWhen(true, nameof(Value))]
    [MemberNotNullWhen(false, nameof(Error))]
    public bool IsSuccess => Error is null;

    public static implicit operator ChatResult<T>(T value) => new(value, null);

    public static implicit operator ChatResult<T>(ChatError error) => new(default, error);
}
