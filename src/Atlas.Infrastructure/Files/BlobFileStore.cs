using Atlas.SharedKernel.Files;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;

namespace Atlas.Infrastructure.Files;

/// <summary>Files in Azure Blob Storage, or its emulator in development: one private container for each area.</summary>
internal sealed class BlobFileStore(BlobServiceClient blobs) : IFileStore
{
    public async Task SaveAsync(string area, string name, Stream content, string contentType, CancellationToken cancellationToken)
    {
        var container = blobs.GetBlobContainerClient(area);
        await container.CreateIfNotExistsAsync(PublicAccessType.None, cancellationToken: cancellationToken).ConfigureAwait(false);
        await container.GetBlobClient(name).UploadAsync(content, new BlobUploadOptions { HttpHeaders = new BlobHttpHeaders { ContentType = contentType } }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<Stream?> OpenAsync(string area, string name, CancellationToken cancellationToken)
    {
        try
        {
            return await blobs.GetBlobContainerClient(area).GetBlobClient(name)
                .OpenReadAsync(new BlobOpenReadOptions(allowModifications: false) { BufferSize = 1024 * 1024 }, cancellationToken).ConfigureAwait(false);
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            return null;
        }
    }

    public async Task DeleteAsync(string area, string name, CancellationToken cancellationToken)
    {
        try
        {
            await blobs.GetBlobContainerClient(area).GetBlobClient(name).DeleteIfExistsAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            // Container never created: nothing to delete.
        }
    }

    public async Task DeleteFolderAsync(string area, string folder, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        var container = blobs.GetBlobContainerClient(area);
        try
        {
            await foreach (var blob in container.GetBlobsAsync(new GetBlobsOptions { Prefix = $"{folder}/" }, cancellationToken).ConfigureAwait(false))
            {
                await container.DeleteBlobIfExistsAsync(blob.Name, cancellationToken: cancellationToken).ConfigureAwait(false);
            }
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            // Container never created: nothing to delete.
        }
    }
}
