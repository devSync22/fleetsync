namespace FleetSync.Modules.Email.Infrastructure.Storage;

/// <summary>
/// Temporary spool storage for email attachment bytes while a message is queued or retrying
/// (docs/design/email-module-plan.md §4–§5). Keys are opaque GUID-based paths so raw caller filenames never reach disk.
/// </summary>
internal interface IAttachmentStorage
{
    Task<string> SaveAsync(Stream content, CancellationToken cancellationToken = default);

    Task<Stream?> OpenReadAsync(string storageKey, CancellationToken cancellationToken = default);

    Task DeleteAsync(string storageKey, CancellationToken cancellationToken = default);
}
