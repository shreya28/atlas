using Atlas.SharedKernel.Files;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Atlas.Infrastructure.Files;

/// <summary>Files in a folder on the server's own disk (M13): for one server, without any storage service.</summary>
internal sealed class DiskFileStore : IFileStore, IHealthCheck
{
    /// <summary>Below this there is no room for uploads, and the database may stop as well.</summary>
    private const long LowSpace = 1024L * 1024 * 1024;

    private readonly string _root;

    public DiskFileStore(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        _root = Path.GetFullPath(root);
        Directory.CreateDirectory(_root);
    }

    public async Task SaveAsync(string area, string name, Stream content, string contentType, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        var path = PathOf(area, name);
        // Written beside its place and then moved there, so that nobody ever reads half a file.
        var unfinished = $"{path}.{Guid.NewGuid():N}.part";
        try
        {
            // A folder deleted at this very moment makes the save fail, which is right: its owner is gone.
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var file = new FileStream(unfinished, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous);
            await using (file.ConfigureAwait(false))
            {
                await content.CopyToAsync(file, cancellationToken).ConfigureAwait(false);
                file.Flush(flushToDisk: true);
            }

            File.Move(unfinished, path, overwrite: true);
        }
        catch
        {
            if (File.Exists(unfinished))
            {
                File.Delete(unfinished);
            }

            throw;
        }
    }

    public Task<Stream?> OpenAsync(string area, string name, CancellationToken cancellationToken)
    {
        try
        {
            return Task.FromResult<Stream?>(new FileStream(PathOf(area, name), FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 81920, FileOptions.Asynchronous));
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return Task.FromResult<Stream?>(null);
        }
    }

    public Task DeleteAsync(string area, string name, CancellationToken cancellationToken)
    {
        var path = PathOf(area, name);
        if (File.Exists(path))
        {
            File.Delete(path);
        }

        return Task.CompletedTask;
    }

    public Task DeleteFolderAsync(string area, string folder, CancellationToken cancellationToken)
    {
        var path = PathOf(area, folder);
        if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: true);
        }

        return Task.CompletedTask;
    }

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            var probe = Path.Combine(_root, $".check-{Guid.NewGuid():N}");
            await File.WriteAllTextAsync(probe, "ok", cancellationToken).ConfigureAwait(false);
            File.Delete(probe);
            return new DriveInfo(_root).AvailableFreeSpace < LowSpace
                ? HealthCheckResult.Degraded("Less than 1 GB of disk space is left.")
                : HealthCheckResult.Healthy();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return HealthCheckResult.Unhealthy("The folder for uploaded files can't be written to.", ex);
        }
    }

    /// <summary>Only plain parts are accepted, so that no name can lead out of the folder.</summary>
    private string PathOf(string area, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(area);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        string[] parts = [area, .. name.Split('/')];
        foreach (var part in parts)
        {
            if (part.Length == 0 || part[0] == '.' || !part.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.'))
            {
                throw new ArgumentException("Not a valid file name.", nameof(name));
            }
        }

        return Path.Combine([_root, .. parts]);
    }
}
