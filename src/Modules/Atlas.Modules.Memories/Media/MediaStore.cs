using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;

namespace Atlas.Modules.Memories.Media;

/// <summary>Photos and videos in a private blob container, named <c>{ownerId}/{mediaId}/{file}</c>. Served only through the API after an access check.</summary>
internal sealed class MediaStore(BlobServiceClient blobs)
{
    public const string Photo = "photo.webp";
    public const string Thumbnail = "thumbnail.webp";
    public const string Video = "video.mp4";

    private BlobContainerClient Container => blobs.GetBlobContainerClient("memories");

    public async Task SaveAsync(Guid owner, Guid media, string file, Stream content, CancellationToken ct)
    {
        await Container.CreateIfNotExistsAsync(PublicAccessType.None, cancellationToken: ct).ConfigureAwait(false);
        await Container.GetBlobClient($"{owner}/{media}/{file}").UploadAsync(content,
            new BlobUploadOptions { HttpHeaders = new BlobHttpHeaders { ContentType = file == Video ? "video/mp4" : "image/webp" } }, ct).ConfigureAwait(false);
    }

    /// <summary>A stream that can start anywhere, so that a video can be wound forward without fetching all of it.</summary>
    public async Task<Stream?> OpenAsync(Guid owner, Guid media, string file, CancellationToken ct)
    {
        try
        {
            return await Container.GetBlobClient($"{owner}/{media}/{file}").OpenReadAsync(new BlobOpenReadOptions(allowModifications: false) { BufferSize = 1024 * 1024 }, ct).ConfigureAwait(false);
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            return null;
        }
    }

    public Task DeleteAsync(Guid owner, Guid media, CancellationToken ct) => DeletePrefixAsync($"{owner}/{media}/", ct);

    /// <summary>Everything a person stored, including anything an interrupted upload left behind.</summary>
    public Task DeleteAllAsync(Guid owner, CancellationToken ct) => DeletePrefixAsync($"{owner}/", ct);

    private async Task DeletePrefixAsync(string prefix, CancellationToken ct)
    {
        try
        {
            await foreach (var blob in Container.GetBlobsAsync(new GetBlobsOptions { Prefix = prefix }, ct).ConfigureAwait(false))
            {
                await Container.DeleteBlobIfExistsAsync(blob.Name, cancellationToken: ct).ConfigureAwait(false);
            }
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            // Container never created: nothing to delete.
        }
    }
}
