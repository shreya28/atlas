namespace Atlas.SharedKernel.Files;

/// <summary>
/// Private files people upload, kept apart by area ("avatars", "memories"). Names are paths of plain parts such as
/// <c>{owner}/{id}/photo.webp</c>, always made by Atlas and never taken from an upload. Files are only served through the
/// API, after an access check.
/// </summary>
public interface IFileStore
{
    /// <summary>Saves the whole file or nothing, and replaces one with the same name.</summary>
    Task SaveAsync(string area, string name, Stream content, string contentType, CancellationToken cancellationToken);

    /// <summary>A stream that can start anywhere, so that a video can be wound forward; null if there is no such file.</summary>
    Task<Stream?> OpenAsync(string area, string name, CancellationToken cancellationToken);

    /// <summary>Deletes the file if it exists.</summary>
    Task DeleteAsync(string area, string name, CancellationToken cancellationToken);

    /// <summary>Deletes everything in a folder; <paramref name="folder"/> has no slash at its end.</summary>
    Task DeleteFolderAsync(string area, string folder, CancellationToken cancellationToken);
}

public static class FileStoreExtensions
{
    public static async Task SaveAsync(this IFileStore files, string area, string name, byte[] content, string contentType, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(files);
        using var stream = new MemoryStream(content, writable: false);
        await files.SaveAsync(area, name, stream, contentType, cancellationToken).ConfigureAwait(false);
    }

    public static async Task<byte[]?> ReadAsync(this IFileStore files, string area, string name, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(files);
        var stream = await files.OpenAsync(area, name, cancellationToken).ConfigureAwait(false);
        if (stream is null)
        {
            return null;
        }

        await using (stream.ConfigureAwait(false))
        {
            using var copy = new MemoryStream();
            await stream.CopyToAsync(copy, cancellationToken).ConfigureAwait(false);
            return copy.ToArray();
        }
    }
}
