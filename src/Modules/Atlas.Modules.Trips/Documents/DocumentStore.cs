using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;

namespace Atlas.Modules.Trips.Documents;

/// <summary>Trip documents in a private blob container, named <c>{tripId}/{documentId}</c>. Served only through the API after an access check.</summary>
internal sealed class DocumentStore(BlobServiceClient blobs)
{
    private const string ContainerName = "trip-documents";

    private BlobContainerClient Container => blobs.GetBlobContainerClient(ContainerName);

    public static string NameFor(Guid tripId, Guid documentId) => $"{tripId}/{documentId}";

    public async Task SaveAsync(string name, byte[] content, string contentType, CancellationToken ct)
    {
        await Container.CreateIfNotExistsAsync(PublicAccessType.None, cancellationToken: ct).ConfigureAwait(false);
        await Container.GetBlobClient(name).UploadAsync(
            BinaryData.FromBytes(content),
            new BlobUploadOptions { HttpHeaders = new BlobHttpHeaders { ContentType = contentType } },
            ct).ConfigureAwait(false);
    }

    public async Task<byte[]?> ReadAsync(string name, CancellationToken ct)
    {
        try
        {
            var result = await Container.GetBlobClient(name).DownloadContentAsync(ct).ConfigureAwait(false);
            return result.Value.Content.ToArray();
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            return null;
        }
    }

    public async Task DeleteAsync(string name, CancellationToken ct)
    {
        try
        {
            await Container.GetBlobClient(name).DeleteIfExistsAsync(cancellationToken: ct).ConfigureAwait(false);
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            // Container never created: nothing to delete.
        }
    }

    /// <summary>Deletes every file under the trip's prefix, including any left behind by an upload that failed half-way.</summary>
    public async Task DeleteTripAsync(Guid tripId, CancellationToken ct)
    {
        try
        {
            await foreach (var blob in Container.GetBlobsAsync(new GetBlobsOptions { Prefix = $"{tripId}/" }, ct).ConfigureAwait(false))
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
