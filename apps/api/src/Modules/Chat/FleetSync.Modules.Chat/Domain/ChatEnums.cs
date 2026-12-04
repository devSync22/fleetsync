namespace FleetSync.Modules.Chat.Domain;

// Sent as kebab-case strings by the host's JSON settings ("coordinator", "event", "seen").

/// <summary>The roles that take part in chat. Allowed pairs: chat-module-plan.md §2 (DI-21).</summary>
internal enum ChatRole
{
    Coordinator,
    Customer,
    Driver,
    Mechanic,
}

/// <summary>Text = written by a person; Event = a trip event shown as a notice (no sender).</summary>
internal enum ChatMessageKind
{
    Text,
    Event,
}

/// <summary>Server-side states only; "sending" and "failed" exist only in the clients.</summary>
internal enum ChatMessageStatus
{
    Sent,
    Seen,
}
