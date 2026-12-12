using FleetSync.Modules.Trips.Application.ProofsOfDelivery;

namespace FleetSync.Modules.Trips.Infrastructure.Drafts;

/// <summary>
/// shortcut: replace with Documents contract (Aravindi) – only this class. With <c>Drafts:Enabled</c>: files on the local
/// disk under <c>Drafts:EvidencePath</c> (App_Data locally, gitignored; a Docker volume such as /app/data/evidence on a
/// demo host). Otherwise <see cref="IsAvailable"/> is false and the endpoints answer 503 <c>trips.storage_unavailable</c>:
/// never pretend a file was kept (DI-44).
/// </summary>
internal sealed class DraftTripEvidenceStore(string root, bool isAvailable) : ITripEvidenceStore
{
    private readonly string _root = Path.GetFullPath(root);

    public bool IsAvailable { get; } = isAvailable;

    public async Task<string> SaveAsync(Stream content, string extension, CancellationToken cancellationToken)
    {
        RequireAvailable();

        // A random name: a client's file name never reaches the file system.
        var now = DateTimeOffset.UtcNow;
        var storageKey = $"{now:yyyy}/{now:MM}/{Guid.CreateVersion7():N}{extension}";
        var path = ResolvePath(storageKey);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        await content.CopyToAsync(file, cancellationToken);
        return storageKey;
    }

    public Task<Stream?> OpenReadAsync(string storageKey, CancellationToken cancellationToken)
    {
        RequireAvailable();
        var path = ResolvePath(storageKey);
        return Task.FromResult<Stream?>(File.Exists(path)
            ? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, useAsync: true)
            : null);
    }

    public Task DeleteAsync(string storageKey, CancellationToken cancellationToken)
    {
        RequireAvailable();
        File.Delete(ResolvePath(storageKey));
        return Task.CompletedTask;
    }

    private void RequireAvailable()
    {
        if (!IsAvailable)
        {
            throw new InvalidOperationException("Trip evidence storage isn't available in this environment.");
        }
    }

    /// <summary>Maps a key to a full path and refuses anything outside the storage root.</summary>
    private string ResolvePath(string storageKey)
    {
        var path = Path.GetFullPath(Path.Combine(_root, storageKey));
        if (!path.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Storage key points outside the evidence folder.");
        }

        return path;
    }
}
