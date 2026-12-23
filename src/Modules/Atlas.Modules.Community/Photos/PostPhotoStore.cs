using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;

namespace Atlas.Modules.Community.Photos;

/// <summary>
/// The posts' own copies of photos, in a container apart from people's private memories and named
/// <c>{authorId}/{photoId}/{file}</c>. Private as well: the API serves them after checking who may see the post.
/// </summary>
internal sealed class PostPhotoStore(BlobServiceClient blobs)
{
    public const string Photo = "photo.webp";
    public const string Thumbnail = "thumbnail.webp";

    private BlobContainerClient Container => blobs.GetBlobContainerClient("community");

    public async Task SaveAsync(Guid author, Guid photo, string file, Stream content, CancellationToken ct)
    {
        await Container.CreateIfNotExistsAsync(PublicAccessType.None, cancellationToken: ct).ConfigureAwait(false);
        await Container.GetBlobClient($"{author}/{photo}/{file}").UploadAsync(content, new BlobUploadOptions { HttpHeaders = new BlobHttpHeaders { ContentType = "image/webp" } }, ct).ConfigureAwait(false);
    }

    public async Task<Stream?> OpenAsync(Guid author, Guid photo, string file, CancellationToken ct)
    {
        try
        {
            return await Container.GetBlobClient($"{author}/{photo}/{file}").OpenReadAsync(new BlobOpenReadOptions(allowModifications: false), ct).ConfigureAwait(false);
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            return null;
        }
    }

    public Task DeleteAsync(Guid author, Guid photo, CancellationToken ct) => DeletePrefixAsync($"{author}/{photo}/", ct);

    public Task DeleteAllAsync(Guid author, CancellationToken ct) => DeletePrefixAsync($"{author}/", ct);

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
