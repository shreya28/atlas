using Atlas.Modules.Community.Domain;
using Atlas.Modules.Community.Persistence;
using Atlas.Modules.Community.Photos;
using Atlas.SharedKernel.Contracts;
using Atlas.SharedKernel.Messaging;
using Atlas.SharedKernel.Results;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Modules.Community.Features;

internal enum FeedScope
{
    /// <summary>From everyone, public only.</summary>
    Everyone,

    /// <summary>From the people you follow, and yourself.</summary>
    Following,

    /// <summary>Public guides and itineraries.</summary>
    Guides,

    /// <summary>What you kept for later.</summary>
    Saved,

    /// <summary>One person's posts.</summary>
    Person,
}

internal sealed record FeedQuery(FeedScope Scope, Guid? ViewerId, string? Cursor, string? PlaceSlug = null, Guid? PersonId = null) : IRequest<PostPage>;

internal sealed class FeedHandler(CommunityDbContext db, CommunityAccess access, PostReader reader) : IRequestHandler<FeedQuery, PostPage>
{
    public async Task<Result<PostPage>> Handle(FeedQuery request, CancellationToken cancellationToken)
    {
        if (!Cursor.TryParse(request.Cursor, Cursor.Newest, out var from))
        {
            return Cursor.Invalid;
        }

        var viewer = request.ViewerId;
        // Written out, and not through Posts(viewer), so that each matches the index made for it.
        var open = db.Posts.Where(p => p.Audience == Audience.Public && p.RemovedAt == null);
        if (request.PlaceSlug is { Length: > 0 } place)
        {
            open = open.Where(p => p.PlaceSlug == place);
        }

        return request.Scope switch
        {
            FeedScope.Everyone => await reader.PageAsync(open, from, viewer, cancellationToken).ConfigureAwait(false),
            FeedScope.Guides => await reader.PageAsync(open.Where(p => p.Kind != PostKind.Post), from, viewer, cancellationToken).ConfigureAwait(false),
            FeedScope.Following => await FollowingAsync(viewer!.Value, from, cancellationToken).ConfigureAwait(false),
            FeedScope.Saved => await reader.PageAsync(access.Posts(viewer).Where(p => db.SavedPosts.Any(s => s.UserId == viewer && s.PostId == p.Id)), from, viewer, cancellationToken).ConfigureAwait(false),
            _ => await reader.PageAsync(access.Posts(viewer).Where(p => p.AuthorId == request.PersonId), from, viewer, cancellationToken).ConfigureAwait(false),
        };
    }

    /// <summary>
    /// The newest few of each person followed, then the newest of those. The work depends on how many people are followed,
    /// not on how much they have ever written.
    /// </summary>
    private async Task<PostPage> FollowingAsync(Guid viewer, Cursor from, CancellationToken ct)
    {
        var people = await db.Follows.Where(f => f.FollowerId == viewer).Select(f => f.FolloweeId).ToListAsync(ct).ConfigureAwait(false);
        Guid[] authors = [.. people, viewer];
        return await reader.PageAsync((at, take) => ByAuthors(db, authors, at, take).ToListAsync(ct), from, viewer, ct).ConfigureAwait(false);
    }

    internal static IQueryable<Post> ByAuthors(CommunityDbContext db, Guid[] authors, Cursor at, int take) => db.Posts.FromSql($"""
        SELECT p.* FROM unnest({authors}) AS a(id)
        CROSS JOIN LATERAL (
            SELECT * FROM community.posts x
            WHERE x.author_id = a.id AND x.audience <> 'Private' AND x.removed_at IS NULL AND (x.published_at, x.id) < ({at.At}, {at.Id})
            ORDER BY x.published_at DESC, x.id DESC LIMIT {take}) p
        """).AsNoTracking().OrderByDescending(p => p.PublishedAt).ThenByDescending(p => p.Id).Take(take);
}

internal sealed record GetPostQuery(Guid PostId, Guid? ViewerId) : IRequest<PostResponse>;

internal sealed class GetPostHandler(CommunityAccess access, PostReader reader) : IRequestHandler<GetPostQuery, PostResponse>
{
    public async Task<Result<PostResponse>> Handle(GetPostQuery request, CancellationToken cancellationToken)
    {
        if (await access.FindPostAsync(request.PostId, request.ViewerId, cancellationToken).ConfigureAwait(false) is not { } post)
        {
            return CommunityErrors.NotFound;
        }

        var people = await access.ShownAsync([post.AuthorId], request.ViewerId, cancellationToken).ConfigureAwait(false);
        return (await reader.ToResponsesAsync([post], people, request.ViewerId, true, cancellationToken).ConfigureAwait(false))[0];
    }
}

internal sealed record GetPhotoQuery(Guid PhotoId, bool Thumbnail, Guid? ViewerId, bool IsModerator) : IRequest<Stream>;

internal sealed class GetPhotoHandler(CommunityDbContext db, CommunityAccess access, PostPhotoStore store) : IRequestHandler<GetPhotoQuery, Stream>
{
    public async Task<Result<Stream>> Handle(GetPhotoQuery request, CancellationToken cancellationToken)
    {
        var found = await db.Photos.Where(p => p.Id == request.PhotoId).Join(db.Posts, p => p.PostId, p => p.Id, (_, p) => new { p.Id, p.AuthorId }).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (found is null
            || (await access.FindPostAsync(found.Id, request.ViewerId, cancellationToken).ConfigureAwait(false) is null
                // A moderator sees what was reported, and nothing else that isn't theirs to see.
                && !(request.IsModerator && await db.Reports.AnyAsync(r => r.SubjectType == SubjectType.Post && r.SubjectId == found.Id, cancellationToken).ConfigureAwait(false))))
        {
            return CommunityErrors.NotFound;
        }

        var content = await store.OpenAsync(found.AuthorId, request.PhotoId, request.Thumbnail ? PostPhotoStore.Thumbnail : PostPhotoStore.Photo, cancellationToken).ConfigureAwait(false);
        return content is null ? CommunityErrors.NotFound : content;
    }
}

internal sealed record TripOutlineQuery(Guid UserId, Guid TripId) : IRequest<TripOutlineResponse>;

internal sealed class TripOutlineHandler(ITripOutlines trips, IPlaceDirectory places) : IRequestHandler<TripOutlineQuery, TripOutlineResponse>
{
    public async Task<Result<TripOutlineResponse>> Handle(TripOutlineQuery request, CancellationToken cancellationToken)
    {
        if (await trips.ReadAsync(request.TripId, request.UserId, cancellationToken).ConfigureAwait(false) is not { } trip)
        {
            return CommunityErrors.NotFound;
        }

        var place = trip.PlaceSlug is null ? null : await places.FindAsync(trip.PlaceSlug, cancellationToken).ConfigureAwait(false);
        return new TripOutlineResponse(trip.Title, place is null ? null : new(place.Slug, place.Name),
            new([.. trip.Days.Select(d => new ItineraryDayBody(d.Title, [.. d.Items.Select(i => new ItineraryItemBody(i.Title, i.Kind, i.Place))]))]));
    }
}
