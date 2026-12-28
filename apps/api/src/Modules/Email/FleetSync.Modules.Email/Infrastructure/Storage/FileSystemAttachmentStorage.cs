using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace FleetSync.Modules.Email.Infrastructure.Storage;

/// <summary>
/// Local disk attachment spool under <see cref="EmailOptions.AttachmentSpoolPath"/>.
/// Files are stored at <c>yyyy/MM/{guid}.bin</c> with a path-traversal guard so user filenames never reach disk.
/// </summary>
internal sealed class FileSystemAttachmentStorage : IAttachmentStorage
{
    private readonly string _spoolRoot;
    private readonly string _spoolRootPrefix;
    private readonly TimeProvider _clock;

    public FileSystemAttachmentStorage(
        IOptions<EmailOptions> options,
        IHostEnvironment environment,
        TimeProvider clock)
    {
        _spoolRoot = Path.GetFullPath(Path.Combine(environment.ContentRootPath, options.Value.AttachmentSpoolPath));
        _spoolRootPrefix = _spoolRoot.EndsWith(Path.DirectorySeparatorChar)
            ? _spoolRoot
            : _spoolRoot + Path.DirectorySeparatorChar;
        _clock = clock;
    }

    public async Task<string> SaveAsync(Stream content, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);

        var now = _clock.GetUtcNow();
        var storageKey = $"{now:yyyy}/{now:MM}/{Guid.CreateVersion7(now):N}.bin";
        var path = ResolvePath(storageKey);

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        await using var file = new FileStream(
            path,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None,
            bufferSize: 4096,
            useAsync: true);

        await content.CopyToAsync(file, cancellationToken);
        await file.FlushAsync(cancellationToken);

        return storageKey;
    }

    public Task<Stream?> OpenReadAsync(string storageKey, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var path = ResolvePath(storageKey);
        if (!File.Exists(path))
        {
            return Task.FromResult<Stream?>(null);
        }

        Stream stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 4096,
            useAsync: true);

        return Task.FromResult<Stream?>(stream);
    }

    public Task DeleteAsync(string storageKey, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(storageKey))
        {
            return Task.CompletedTask;
        }

        var path = ResolvePath(storageKey);
        if (File.Exists(path))
        {
            File.Delete(path);
        }

        return Task.CompletedTask;
    }

    /// <summary>Resolves a relative storage key and rejects any path escaping the spool root.</summary>
    private string ResolvePath(string storageKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(storageKey);

        if (Path.IsPathRooted(storageKey))
        {
            throw new InvalidOperationException($"Attachment storage key '{storageKey}' must be relative to the spool directory.");
        }

        var fullPath = Path.GetFullPath(Path.Combine(_spoolRoot, storageKey));
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!fullPath.StartsWith(_spoolRootPrefix, comparison))
        {
            throw new InvalidOperationException($"Attachment storage key '{storageKey}' escapes the spool directory.");
        }

        return fullPath;
    }
}
