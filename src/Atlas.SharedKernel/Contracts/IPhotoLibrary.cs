namespace Atlas.SharedKernel.Contracts;

/// <summary>A person's own photo, ready to be copied. Hidden data such as the location was removed when it was uploaded.</summary>
public sealed record OwnPhoto(Stream Photo, Stream Thumbnail, int Width, int Height) : IAsyncDisposable
{
    public async ValueTask DisposeAsync()
    {
        await Photo.DisposeAsync().ConfigureAwait(false);
        await Thumbnail.DisposeAsync().ConfigureAwait(false);
    }
}

/// <summary>Lets another module copy a photo its owner chose (implemented by Memories). Nobody else's, not even one shared with them.</summary>
public interface IPhotoLibrary
{
    Task<OwnPhoto?> OpenAsync(Guid ownerId, Guid photoId, CancellationToken cancellationToken);
}
