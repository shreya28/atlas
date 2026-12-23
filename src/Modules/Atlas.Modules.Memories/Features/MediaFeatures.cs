using System.Globalization;
using Atlas.AI.Contracts;
using Atlas.Modules.Memories.Domain;
using Atlas.Modules.Memories.Media;
using Atlas.Modules.Memories.Persistence;
using Atlas.SharedKernel.Domain;
using Atlas.SharedKernel.Messaging;
using Atlas.SharedKernel.Results;
using Atlas.SharedKernel.Time;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Atlas.Modules.Memories.Features;

internal static class MediaRules
{
    public const string DateProblem = "Choose a date from 1900 until today.";

    // Tomorrow is allowed: it may already be tomorrow where the person is.
    public static bool IsPossible(DateOnly date) => date.Year >= 1900 && date <= DateOnly.FromDateTime(DateTime.UtcNow).AddDays(1);

    public static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}

/// <summary>Keeps two photos at most in memory at a time: a large one takes a few hundred megabytes while it is read.</summary>
internal sealed class PhotoTurn : IDisposable
{
    private readonly SemaphoreSlim turns = new(2);

    public async Task<T> RunAsync<T>(Func<T> work, CancellationToken ct)
    {
        await turns.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await Task.Run(work, ct).ConfigureAwait(false);
        }
        finally
        {
            turns.Release();
        }
    }

    public void Dispose() => turns.Dispose();
}

internal sealed record UploadMediaCommand(Guid UserId, Stream Content, DateOnly? Date, Guid? TripId, bool KeepLocation, Guid? RequestKey) : IRequest<MediaResponse>;

internal sealed partial class UploadMediaHandler(MemoriesDbContext db, MediaStore store, MemoryAccess access, PhotoTurn turn, IClock clock, ILogger<UploadMediaHandler> logger) : IRequestHandler<UploadMediaCommand, MediaResponse>
{
    public async Task<Result<MediaResponse>> Handle(UploadMediaCommand request, CancellationToken cancellationToken)
    {
        if (await EarlierAsync(request, cancellationToken).ConfigureAwait(false) is { } earlier)
        {
            return MemoryAccess.ToResponse(earlier, request.UserId);
        }

        if (request.Date is { } date && !MediaRules.IsPossible(date))
        {
            return MemoryErrors.Invalid("date", MediaRules.DateProblem);
        }

        if (await access.CheckTripAsync(request.UserId, request.TripId, Visibility.Private, cancellationToken).ConfigureAwait(false) is { } wrong)
        {
            return wrong;
        }

        var used = await db.Media.Where(m => m.OwnerId == request.UserId).GroupBy(_ => 1).Select(g => new { Count = g.Count(), Bytes = g.Sum(m => m.SizeBytes) }).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (used is not null && (used.Count >= MediaItem.MaxPerPerson || used.Bytes >= MediaItem.QuotaBytesPerPerson))
        {
            return MemoryErrors.StorageFull;
        }

        var id = Ids.New();
        var head = new byte[12];
        var read = await request.Content.ReadAtLeastAsync(head, head.Length, throwOnEndOfStream: false, cancellationToken).ConfigureAwait(false);
        request.Content.Position = 0;
        var today = DateOnly.FromDateTime(clock.UtcNow.UtcDateTime);
        MediaItem item;
        List<(string Name, Stream Content)> files = [];
        try
        {
            if (read == 12 && head.AsSpan(4, 4).SequenceEqual("ftyp"u8))
            {
                if (request.Content.Length > MediaItem.MaxVideoBytes)
                {
                    return MemoryErrors.Invalid("file", "Choose a video of up to 100 MB.");
                }

                // A copy on disk, which goes when it is closed: a video is too large to hold in memory.
                var copy = new FileStream(Path.Combine(Path.GetTempPath(), $"atlas-{id:N}.mp4"), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81_920, FileOptions.DeleteOnClose | FileOptions.Asynchronous);
                files.Add((MediaStore.Video, copy));
                await request.Content.CopyToAsync(copy, cancellationToken).ConfigureAwait(false);
                if (Mp4Cleaner.Clean(copy) is not { } video)
                {
                    return MemoryErrors.Invalid("file", "The video couldn’t be read. Use an MP4 or MOV file.");
                }

                copy.Position = 0;
                item = new(id)
                {
                    OwnerId = request.UserId, Kind = MediaKind.Video, SizeBytes = copy.Length, Width = video.Width, Height = video.Height, DurationSeconds = video.DurationSeconds,
                    TakenOn = request.Date ?? today, TripId = request.TripId, RequestKey = request.RequestKey,
                };
            }
            else
            {
                if (request.Content.Length > MediaItem.MaxPhotoBytes)
                {
                    return MemoryErrors.Invalid("file", "Choose a photo of up to 25 MB, or an MP4 or MOV video of up to 100 MB.");
                }

                var (photo, problem) = await turn.RunAsync(() =>
                {
                    using var buffer = new MemoryStream((int)request.Content.Length);
                    request.Content.CopyTo(buffer);
                    return PhotoProcessor.Process(buffer.ToArray());
                }, cancellationToken).ConfigureAwait(false);
                if (photo is null)
                {
                    return MemoryErrors.Invalid("file", problem == "Use a JPEG, PNG or WebP photo." ? "Use a JPEG, PNG or WebP photo, or an MP4 or MOV video." : problem!);
                }

                files.Add((MediaStore.Photo, new MemoryStream(photo.Display, writable: false)));
                files.Add((MediaStore.Thumbnail, new MemoryStream(photo.Thumbnail, writable: false)));
                var taken = photo.Facts.TakenOn is { } t && MediaRules.IsPossible(t) ? t : request.Date ?? today;
                item = new(id)
                {
                    OwnerId = request.UserId, Kind = MediaKind.Photo, SizeBytes = photo.Display.Length + photo.Thumbnail.Length, Width = photo.Width, Height = photo.Height, TakenOn = taken,
                    TripId = request.TripId, RequestKey = request.RequestKey,
                    Latitude = request.KeepLocation ? photo.Facts.Latitude : null, Longitude = request.KeepLocation ? photo.Facts.Longitude : null,
                };
            }

            if ((used?.Bytes ?? 0) + item.SizeBytes > MediaItem.QuotaBytesPerPerson)
            {
                return MemoryErrors.StorageFull;
            }

            try
            {
                foreach (var (name, content) in files)
                {
                    await store.SaveAsync(request.UserId, id, name, content, cancellationToken).ConfigureAwait(false);
                }

                db.Media.Add(item);
                await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // No row points at the files, so remove them rather than leave a private photo nobody can see or delete.
                LogOrphanRemoved(ex);
                await store.DeleteAsync(request.UserId, id, CancellationToken.None).ConfigureAwait(false);
                db.ChangeTracker.Clear();
                if (ex is DbUpdateException && await EarlierAsync(request, cancellationToken).ConfigureAwait(false) is { } same)
                {
                    return MemoryAccess.ToResponse(same, request.UserId); // The same upload, sent twice at once.
                }

                throw;
            }
        }
        finally
        {
            foreach (var (_, content) in files)
            {
                await content.DisposeAsync().ConfigureAwait(false);
            }
        }

        return MemoryAccess.ToResponse(item, request.UserId);
    }

    private async Task<MediaItem?> EarlierAsync(UploadMediaCommand request, CancellationToken ct) => request.RequestKey is not { } key ? null
        : await db.Media.AsNoTracking().SingleOrDefaultAsync(m => m.OwnerId == request.UserId && m.RequestKey == key, ct).ConfigureAwait(false);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Removing the files of a photo or video that could not be saved")]
    private partial void LogOrphanRemoved(Exception ex);
}

internal sealed record MediaFile(Stream Content, string ContentType, string FileName);

internal sealed record GetMediaFileQuery(Guid UserId, Guid MediaId, bool Thumbnail) : IRequest<MediaFile>;

internal sealed class GetMediaFileHandler(MemoriesDbContext db, MediaStore store, MemoryAccess access) : IRequestHandler<GetMediaFileQuery, MediaFile>
{
    public async Task<Result<MediaFile>> Handle(GetMediaFileQuery request, CancellationToken cancellationToken)
    {
        var media = await db.Media.AsNoTracking().SingleOrDefaultAsync(m => m.Id == request.MediaId, cancellationToken).ConfigureAwait(false);
        if (media is null || (request.Thumbnail && media.Kind == MediaKind.Video) || !await access.SeesAsync(request.UserId, media, cancellationToken).ConfigureAwait(false))
        {
            return MemoryErrors.NotFound;
        }

        var name = media.Kind == MediaKind.Video ? MediaStore.Video : request.Thumbnail ? MediaStore.Thumbnail : MediaStore.Photo;
        var content = await store.OpenAsync(media.OwnerId, media.Id, name, cancellationToken).ConfigureAwait(false);
        return content is null ? MemoryErrors.NotFound
            : new MediaFile(content, media.Kind == MediaKind.Video ? "video/mp4" : "image/webp", string.Create(CultureInfo.InvariantCulture, $"atlas-{media.TakenOn:yyyy-MM-dd}{Path.GetExtension(name)}"));
    }
}

internal sealed record EditMediaCommand(Guid UserId, Guid MediaId, EditMediaRequest Body) : IRequest<MediaResponse>;

internal sealed class EditMediaValidator : AbstractValidator<EditMediaCommand>
{
    public EditMediaValidator()
    {
        RuleFor(x => x.Body.Caption).MaximumLength(MediaItem.MaxCaption).WithMessage($"Use up to {MediaItem.MaxCaption} characters.");
        RuleFor(x => x.Body.Place).MaximumLength(MediaItem.MaxPlace).WithMessage($"Use up to {MediaItem.MaxPlace} characters.");
        RuleFor(x => x.Body.Date).Must(MediaRules.IsPossible).WithMessage(MediaRules.DateProblem);
    }
}

internal sealed class EditMediaHandler(MemoriesDbContext db, MemoryAccess access, ISearchIndex index) : IRequestHandler<EditMediaCommand, MediaResponse>
{
    public async Task<Result<MediaResponse>> Handle(EditMediaCommand request, CancellationToken cancellationToken)
    {
        var media = await db.Media.SingleOrDefaultAsync(m => m.Id == request.MediaId && m.OwnerId == request.UserId, cancellationToken).ConfigureAwait(false);
        if (media is null)
        {
            return MemoryErrors.NotFound;
        }

        if (request.Body.TripId != media.TripId && await access.CheckTripAsync(request.UserId, request.Body.TripId, Visibility.Private, cancellationToken).ConfigureAwait(false) is { } wrong)
        {
            return wrong;
        }

        media.Caption = MediaRules.Clean(request.Body.Caption);
        media.PlaceName = MediaRules.Clean(request.Body.Place);
        media.TakenOn = request.Body.Date;
        media.TripId = request.Body.TripId;
        if (!request.Body.KeepLocation)
        {
            media.Latitude = media.Longitude = null;
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        index.Changed(MediaSearchSource.SourceName, [media.Id]);
        return MemoryAccess.ToResponse(media, request.UserId);
    }
}

internal sealed record DeleteMediaCommand(Guid UserId, Guid MediaId) : IRequest<Unit>;

internal sealed class DeleteMediaHandler(MemoriesDbContext db, MediaStore store, ISearchIndex index) : IRequestHandler<DeleteMediaCommand, Unit>
{
    public async Task<Result<Unit>> Handle(DeleteMediaCommand request, CancellationToken cancellationToken)
    {
        if (await db.Media.AnyAsync(m => m.Id == request.MediaId && m.OwnerId == request.UserId, cancellationToken).ConfigureAwait(false))
        {
            // Files first: if that fails, the photo is still listed and can be deleted again.
            await store.DeleteAsync(request.UserId, request.MediaId, cancellationToken).ConfigureAwait(false);
            await db.Media.Where(m => m.Id == request.MediaId && m.OwnerId == request.UserId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
            await index.RemoveAsync(MediaSearchSource.SourceName, [request.MediaId], CancellationToken.None).ConfigureAwait(false);
        }

        return Unit.Value;
    }
}

/// <summary>One's own photos, videos and journal entries, newest first. <paramref name="Cursor"/> is the last page's <c>nextCursor</c>.</summary>
internal sealed record TimelineQuery(Guid UserId, string? Cursor, Guid? TripId, bool MediaOnly) : IRequest<TimelineResponse>;

internal sealed class TimelineHandler(MemoriesDbContext db) : IRequestHandler<TimelineQuery, TimelineResponse>
{
    private const int PageSize = 60;
    private const int ExcerptLength = 200;

    public async Task<Result<TimelineResponse>> Handle(TimelineQuery request, CancellationToken cancellationToken)
    {
        var media = db.Media.Where(m => m.OwnerId == request.UserId && (request.TripId == null || m.TripId == request.TripId)).Select(m => new { Date = m.TakenOn, m.Id, IsEntry = false });
        var all = request.MediaOnly ? media : media.Concat(
            db.Entries.Where(e => db.Journals.Any(j => j.Id == e.JournalId && j.OwnerId == request.UserId && (request.TripId == null || j.TripId == request.TripId)))
                .Select(e => new { Date = e.HappenedOn, e.Id, IsEntry = true }));
        if (request.Cursor is { Length: > 0 } cursor)
        {
            var parts = cursor.Split('_');
            if (parts.Length != 2 || !DateOnly.TryParseExact(parts[0], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) || !Guid.TryParse(parts[1], out var id))
            {
                return MemoryErrors.Invalid("cursor", "Start again from the first page.");
            }

            all = all.Where(x => x.Date < date || (x.Date == date && x.Id.CompareTo(id) < 0));
        }

        var page = await all.OrderByDescending(x => x.Date).ThenByDescending(x => x.Id).Take(PageSize + 1).ToListAsync(cancellationToken).ConfigureAwait(false);
        var shown = page.Take(PageSize).ToList();
        var mediaIds = shown.Where(x => !x.IsEntry).Select(x => x.Id).ToList();
        var entryIds = shown.Where(x => x.IsEntry).Select(x => x.Id).ToList();
        var items = await db.Media.AsNoTracking().Where(m => mediaIds.Contains(m.Id)).ToDictionaryAsync(m => m.Id, cancellationToken).ConfigureAwait(false);
        var entries = await db.Entries.AsNoTracking().Where(e => entryIds.Contains(e.Id))
            .Join(db.Journals, e => e.JournalId, j => j.Id, (e, j) => new { e.Id, e.JournalId, JournalTitle = j.Title, e.Title, Excerpt = e.Body.Substring(0, ExcerptLength), e.PlaceName })
            .ToDictionaryAsync(e => e.Id, cancellationToken).ConfigureAwait(false);
        var used = await db.Media.Where(m => m.OwnerId == request.UserId).SumAsync(m => m.SizeBytes, cancellationToken).ConfigureAwait(false);
        return new TimelineResponse(
            [.. shown.Select(x => x.IsEntry
                ? entries.TryGetValue(x.Id, out var e) ? new TimelineItem(x.Date, null, new(e.Id, e.JournalId, e.JournalTitle, e.Title, e.Excerpt, e.PlaceName)) : null
                : items.TryGetValue(x.Id, out var m) ? new TimelineItem(x.Date, MemoryAccess.ToResponse(m, request.UserId), null) : null).OfType<TimelineItem>()],
            page.Count > PageSize ? string.Create(CultureInfo.InvariantCulture, $"{shown[^1].Date:yyyyMMdd}_{shown[^1].Id}") : null,
            new(used, MediaItem.QuotaBytesPerPerson));
    }
}
