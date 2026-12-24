using Atlas.SharedKernel.Files;

namespace Atlas.Modules.Memories.Media;

/// <summary>Private photos and videos, named <c>{ownerId}/{mediaId}/{file}</c>. Served only through the API after an access check.</summary>
internal sealed class MediaStore(IFileStore files)
{
    public const string Photo = "photo.webp";
    public const string Thumbnail = "thumbnail.webp";
    public const string Video = "video.mp4";

    private const string Area = "memories";

    public Task SaveAsync(Guid owner, Guid media, string file, Stream content, CancellationToken ct) =>
        files.SaveAsync(Area, $"{owner}/{media}/{file}", content, file == Video ? "video/mp4" : "image/webp", ct);

    /// <summary>A stream that can start anywhere, so that a video can be wound forward without fetching all of it.</summary>
    public Task<Stream?> OpenAsync(Guid owner, Guid media, string file, CancellationToken ct) => files.OpenAsync(Area, $"{owner}/{media}/{file}", ct);

    public Task DeleteAsync(Guid owner, Guid media, CancellationToken ct) => files.DeleteFolderAsync(Area, $"{owner}/{media}", ct);

    /// <summary>Everything a person stored, including anything an interrupted upload left behind.</summary>
    public Task DeleteAllAsync(Guid owner, CancellationToken ct) => files.DeleteFolderAsync(Area, $"{owner}", ct);
}
