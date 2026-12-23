using Atlas.Modules.Memories.Domain;
using Atlas.Modules.Memories.Media;
using Atlas.Modules.Memories.Persistence;
using Atlas.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Modules.Memories.Features;

internal sealed class PhotoLibrary(MemoriesDbContext db, MediaStore store) : IPhotoLibrary
{
    public async Task<OwnPhoto?> OpenAsync(Guid ownerId, Guid photoId, CancellationToken cancellationToken)
    {
        var item = await db.Media.AsNoTracking().SingleOrDefaultAsync(m => m.Id == photoId && m.OwnerId == ownerId && m.Kind == MediaKind.Photo, cancellationToken).ConfigureAwait(false);
        if (item is null || await store.OpenAsync(ownerId, photoId, MediaStore.Photo, cancellationToken).ConfigureAwait(false) is not { } photo)
        {
            return null;
        }

        if (await store.OpenAsync(ownerId, photoId, MediaStore.Thumbnail, cancellationToken).ConfigureAwait(false) is not { } thumbnail)
        {
            await photo.DisposeAsync().ConfigureAwait(false);
            return null;
        }

        return new(photo, thumbnail, item.Width, item.Height);
    }
}
