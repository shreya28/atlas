using Atlas.SharedKernel.Domain;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;

namespace Atlas.Modules.Identity.Avatars;

/// <summary>Avatars in a private blob container. They are only ever served through the API, after an access check.</summary>
internal sealed class AvatarStore(BlobServiceClient blobs)
{
    private const string ContainerName = "avatars";

    private BlobContainerClient Container => blobs.GetBlobContainerClient(ContainerName);

    public async Task<string> SaveAsync(Guid userId, byte[] webp, CancellationToken ct)
    {
        await Container.CreateIfNotExistsAsync(PublicAccessType.None, cancellationToken: ct).ConfigureAwait(false);
        var name = $"{userId}/{Ids.New()}.webp";
        await Container.GetBlobClient(name).UploadAsync(
            BinaryData.FromBytes(webp),
            new BlobUploadOptions { HttpHeaders = new BlobHttpHeaders { ContentType = "image/webp" } },
            ct).ConfigureAwait(false);
        return name;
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

    public async Task DeleteAsync(string? name, CancellationToken ct)
    {
        if (name is null)
        {
            return;
        }

        try
        {
            await Container.GetBlobClient(name).DeleteIfExistsAsync(cancellationToken: ct).ConfigureAwait(false);
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            // Container never created: nothing to delete.
        }
    }
}
