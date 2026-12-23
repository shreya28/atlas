using Atlas.Modules.Memories.Domain;
using Atlas.Modules.Memories.Persistence;
using Atlas.SharedKernel.Contracts;
using Atlas.SharedKernel.Domain;
using Atlas.SharedKernel.Messaging;
using Atlas.SharedKernel.Results;
using Atlas.SharedKernel.Time;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Modules.Memories.Features;

internal sealed record ListAlbumsQuery(Guid UserId) : IRequest<IReadOnlyList<AlbumSummary>>;

internal sealed class ListAlbumsHandler(MemoriesDbContext db, MemoryAccess access, IPeople people) : IRequestHandler<ListAlbumsQuery, IReadOnlyList<AlbumSummary>>
{
    public async Task<Result<IReadOnlyList<AlbumSummary>>> Handle(ListAlbumsQuery request, CancellationToken cancellationToken)
    {
        var trips = await access.TripsAsync(request.UserId, cancellationToken).ConfigureAwait(false);
        var ids = trips.Keys.ToList();
        var found = await db.Albums.AsNoTracking()
            .Where(a => a.OwnerId == request.UserId || (a.Visibility == Visibility.Trip && a.TripId != null && ids.Contains(a.TripId.Value)))
            .OrderByDescending(a => a.CreatedAt)
            .Select(a => new
            {
                Album = a,
                Items = db.AlbumItems.Count(i => i.AlbumId == a.Id),
                Cover = db.Media.Where(m => m.Kind == MediaKind.Photo && db.AlbumItems.Any(i => i.AlbumId == a.Id && i.MediaId == m.Id)).OrderBy(m => m.TakenOn).ThenBy(m => m.Id).Select(m => (Guid?)m.Id).FirstOrDefault(),
            })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var visible = found.Where(f => f.Album.OwnerId == request.UserId || trips[f.Album.TripId!.Value].Members.Contains(f.Album.OwnerId)).ToList();
        var names = await people.NamesAsync([.. visible.Select(f => f.Album.OwnerId).Distinct()], cancellationToken).ConfigureAwait(false);
        return visible.Select(f => new AlbumSummary(
            f.Album.Id, f.Album.Title, f.Album.TripId is { } t && trips.TryGetValue(t, out var trip) ? new(trip.Id, trip.Title) : null,
            f.Album.Visibility.ToString().ToLowerInvariant(), f.Album.OwnerId == request.UserId, names.GetValueOrDefault(f.Album.OwnerId) ?? "Someone", f.Items, f.Cover)).ToList();
    }
}

internal sealed record GetAlbumQuery(Guid UserId, Guid AlbumId) : IRequest<AlbumResponse>;

internal sealed class GetAlbumHandler(MemoriesDbContext db, MemoryAccess access, IPeople people) : IRequestHandler<GetAlbumQuery, AlbumResponse>
{
    public async Task<Result<AlbumResponse>> Handle(GetAlbumQuery request, CancellationToken cancellationToken)
    {
        var album = await db.Albums.AsNoTracking().SingleOrDefaultAsync(a => a.Id == request.AlbumId, cancellationToken).ConfigureAwait(false);
        if (album is null || !await access.SeesAsync(request.UserId, album.OwnerId, album.Visibility, album.TripId, cancellationToken).ConfigureAwait(false))
        {
            return MemoryErrors.NotFound;
        }

        var items = await db.Media.AsNoTracking().Where(m => db.AlbumItems.Any(i => i.AlbumId == album.Id && i.MediaId == m.Id)).OrderBy(m => m.TakenOn).ThenBy(m => m.Id).ToListAsync(cancellationToken).ConfigureAwait(false);
        var names = await people.NamesAsync([album.OwnerId], cancellationToken).ConfigureAwait(false);
        return new AlbumResponse(
            album.Id, album.Title, await access.TagAsync(request.UserId, album.TripId, cancellationToken).ConfigureAwait(false), album.Visibility.ToString().ToLowerInvariant(),
            album.OwnerId == request.UserId, names.GetValueOrDefault(album.OwnerId) ?? "Someone", album.Version, [.. items.Select(m => MemoryAccess.ToResponse(m, request.UserId))]);
    }
}

internal sealed record SaveAlbumCommand(Guid UserId, Guid? AlbumId, SaveAlbumRequest Body) : IRequest<SavedResponse>;

internal sealed class SaveAlbumValidator : AbstractValidator<SaveAlbumCommand>
{
    public SaveAlbumValidator()
    {
        RuleFor(x => x.Body.Title).Must(t => !string.IsNullOrWhiteSpace(t)).WithMessage("Give it a title.")
            .MaximumLength(Album.MaxTitle).WithMessage($"Use up to {Album.MaxTitle} characters.");
        RuleFor(x => x.Body.Visibility).IsEnumName(typeof(Visibility), caseSensitive: false).WithMessage("Choose who can see it.");
        RuleFor(x => x.Body.Version).NotNull().When(x => x.AlbumId is not null).WithMessage("Send the version you read.");
    }
}

internal sealed class SaveAlbumHandler(MemoriesDbContext db, MemoryAccess access, ShareNotices notices) : IRequestHandler<SaveAlbumCommand, SavedResponse>
{
    public async Task<Result<SavedResponse>> Handle(SaveAlbumCommand request, CancellationToken cancellationToken)
    {
        var visibility = Enum.Parse<Visibility>(request.Body.Visibility, ignoreCase: true);
        if (await access.CheckTripAsync(request.UserId, request.Body.TripId, visibility, cancellationToken).ConfigureAwait(false) is { } wrong)
        {
            return wrong;
        }

        Album? album;
        if (request.AlbumId is { } id)
        {
            album = await db.Albums.SingleOrDefaultAsync(a => a.Id == id && a.OwnerId == request.UserId, cancellationToken).ConfigureAwait(false);
            if (album is null)
            {
                return MemoryErrors.NotFound;
            }

            if (album.Version != request.Body.Version)
            {
                return MemoryErrors.Changed;
            }
        }
        else
        {
            if (await db.Albums.CountAsync(a => a.OwnerId == request.UserId, cancellationToken).ConfigureAwait(false) >= Album.MaxPerPerson)
            {
                return MemoryErrors.TooMany;
            }

            album = new(Ids.New()) { OwnerId = request.UserId, Title = "" };
            db.Albums.Add(album);
        }

        var newlyShared = visibility == Visibility.Trip && (album.Visibility != Visibility.Trip || album.TripId != request.Body.TripId);
        album.Title = request.Body.Title.Trim();
        album.TripId = request.Body.TripId;
        album.Visibility = visibility;
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            return MemoryErrors.Changed;
        }

        if (newlyShared)
        {
            await notices.SendAsync(request.UserId, album.TripId!.Value, "an album", $"/memories/albums/{album.Id}", cancellationToken).ConfigureAwait(false);
        }

        return new SavedResponse(album.Id);
    }
}

/// <summary>Deletes the album. The photos in it stay.</summary>
internal sealed record DeleteAlbumCommand(Guid UserId, Guid AlbumId) : IRequest<Unit>;

internal sealed class DeleteAlbumHandler(MemoriesDbContext db) : IRequestHandler<DeleteAlbumCommand, Unit>
{
    public async Task<Result<Unit>> Handle(DeleteAlbumCommand request, CancellationToken cancellationToken)
    {
        await db.Albums.Where(a => a.Id == request.AlbumId && a.OwnerId == request.UserId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        return Unit.Value;
    }
}

internal sealed record AddToAlbumCommand(Guid UserId, Guid AlbumId, AddToAlbumRequest Body) : IRequest<Unit>;

internal sealed class AddToAlbumHandler(MemoriesDbContext db, IClock clock) : IRequestHandler<AddToAlbumCommand, Unit>
{
    public async Task<Result<Unit>> Handle(AddToAlbumCommand request, CancellationToken cancellationToken)
    {
        var wanted = (request.Body.MediaIds ?? []).Distinct().ToArray();
        if (wanted.Length is 0 or > Album.MaxItems)
        {
            return MemoryErrors.Invalid("mediaIds", $"Choose between 1 and {Album.MaxItems} photos and videos.");
        }

        if (!await db.Albums.AnyAsync(a => a.Id == request.AlbumId && a.OwnerId == request.UserId, cancellationToken).ConfigureAwait(false))
        {
            return MemoryErrors.NotFound;
        }

        if (await db.Media.CountAsync(m => m.OwnerId == request.UserId && wanted.Contains(m.Id), cancellationToken).ConfigureAwait(false) != wanted.Length)
        {
            return MemoryErrors.Invalid("mediaIds", "One of the photos isn’t there any more.");
        }

        if (await db.AlbumItems.CountAsync(i => i.AlbumId == request.AlbumId && !wanted.Contains(i.MediaId), cancellationToken).ConfigureAwait(false) + wanted.Length > Album.MaxItems)
        {
            return MemoryErrors.TooMany;
        }

        // Adding what is already there changes nothing, however often it is asked.
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO memories.album_items (album_id, media_id, added_at)
            SELECT {request.AlbumId}, m.id, {clock.UtcNow} FROM memories.media m WHERE m.id = ANY({wanted}) AND m.owner_id = {request.UserId}
            ON CONFLICT DO NOTHING
            """, cancellationToken).ConfigureAwait(false);
        return Unit.Value;
    }
}

internal sealed record RemoveFromAlbumCommand(Guid UserId, Guid AlbumId, Guid MediaId) : IRequest<Unit>;

internal sealed class RemoveFromAlbumHandler(MemoriesDbContext db) : IRequestHandler<RemoveFromAlbumCommand, Unit>
{
    public async Task<Result<Unit>> Handle(RemoveFromAlbumCommand request, CancellationToken cancellationToken)
    {
        await db.AlbumItems.Where(i => i.AlbumId == request.AlbumId && i.MediaId == request.MediaId && db.Albums.Any(a => a.Id == i.AlbumId && a.OwnerId == request.UserId))
            .ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        return Unit.Value;
    }
}
