using Atlas.SharedKernel.Files;

namespace Atlas.Modules.Community.Photos;

/// <summary>
/// The posts' own copies of photos, apart from people's private memories and named <c>{authorId}/{photoId}/{file}</c>.
/// Private as well: the API serves them after checking who may see the post.
/// </summary>
internal sealed class PostPhotoStore(IFileStore files)
{
    public const string Photo = "photo.webp";
    public const string Thumbnail = "thumbnail.webp";

    private const string Area = "community";

    public Task SaveAsync(Guid author, Guid photo, string file, Stream content, CancellationToken ct) => files.SaveAsync(Area, $"{author}/{photo}/{file}", content, "image/webp", ct);

    public Task<Stream?> OpenAsync(Guid author, Guid photo, string file, CancellationToken ct) => files.OpenAsync(Area, $"{author}/{photo}/{file}", ct);

    public Task DeleteAsync(Guid author, Guid photo, CancellationToken ct) => files.DeleteFolderAsync(Area, $"{author}/{photo}", ct);

    public Task DeleteAllAsync(Guid author, CancellationToken ct) => files.DeleteFolderAsync(Area, $"{author}", ct);
}
