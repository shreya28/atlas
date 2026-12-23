using Atlas.Modules.Community.Domain;
using Atlas.Modules.Community.Persistence;
using Atlas.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Modules.Community.Features;

/// <summary>Turns posts into what the web app shows, and reads feeds page by page.</summary>
internal sealed class PostReader(CommunityDbContext db, CommunityAccess access)
{
    public const int PageSize = 20;
    private const int MaxRounds = 5;
    private const int ExcerptLength = 400;

    /// <summary>
    /// Reads until a page is full. Rows whose author can't be shown are skipped, so a page may need more than one round;
    /// after a few rounds it returns what it has, with a cursor to go on from.
    /// </summary>
    public async Task<PostPage> PageAsync(Func<Cursor, int, Task<List<Post>>> read, Cursor from, Guid? viewer, CancellationToken ct)
    {
        var shown = new List<Post>();
        var people = new Dictionary<Guid, PublicPerson>();
        var at = from;
        var more = true;
        for (var round = 0; round < MaxRounds && more && shown.Count < PageSize; round++)
        {
            var rows = await read(at, PageSize + 1).ConfigureAwait(false);
            more = rows.Count > PageSize;
            foreach (var (id, person) in await access.ShownAsync(rows.Select(r => r.AuthorId), viewer, ct).ConfigureAwait(false))
            {
                people[id] = person;
            }

            foreach (var row in rows.Take(PageSize))
            {
                if (shown.Count == PageSize)
                {
                    more = true;
                    break;
                }

                at = new(row.PublishedAt, row.Id);
                if (people.ContainsKey(row.AuthorId))
                {
                    shown.Add(row);
                }
            }
        }

        return new(await ToResponsesAsync(shown, people, viewer, false, ct).ConfigureAwait(false), more ? at.ToString() : null);
    }

    public Task<PostPage> PageAsync(IQueryable<Post> posts, Cursor from, Guid? viewer, CancellationToken ct) =>
        PageAsync((at, take) => Before(posts, at, take).ToListAsync(ct), from, viewer, ct);

    internal static IQueryable<Post> Before(IQueryable<Post> posts, Cursor at, int take) =>
        posts.AsNoTracking().Where(p => EF.Functions.LessThan(ValueTuple.Create(p.PublishedAt, p.Id), ValueTuple.Create(at.At, at.Id)))
            .OrderByDescending(p => p.PublishedAt).ThenByDescending(p => p.Id).Take(take);

    public async Task<IReadOnlyList<PostResponse>> ToResponsesAsync(IReadOnlyList<Post> posts, IReadOnlyDictionary<Guid, PublicPerson> people, Guid? viewer, bool whole, CancellationToken ct)
    {
        var ids = posts.Select(p => p.Id).ToList();
        var photos = (await db.Photos.AsNoTracking().Where(p => ids.Contains(p.PostId)).OrderBy(p => p.Position).ToListAsync(ct).ConfigureAwait(false)).ToLookup(p => p.PostId);
        HashSet<Guid> liked = viewer is null ? [] : [.. await db.Likes.Where(l => l.UserId == viewer && ids.Contains(l.PostId)).Select(l => l.PostId).ToListAsync(ct).ConfigureAwait(false)];
        HashSet<Guid> saved = viewer is null ? [] : [.. await db.SavedPosts.Where(s => s.UserId == viewer && ids.Contains(s.PostId)).Select(s => s.PostId).ToListAsync(ct).ConfigureAwait(false)];
        return [.. posts.Select(p =>
        {
            var cut = !whole && p.Kind != PostKind.Post && p.Body.Length > ExcerptLength;
            return new PostResponse(
                p.Id, Name(p.Kind), p.Title, cut ? Excerpt(p.Body) : p.Body, cut, CommunityAccess.Tag(people[p.AuthorId]),
                p.PlaceSlug is { } slug ? new(slug, p.PlaceName!) : null, Name(p.Audience), p.PublishedAt, p.EditedAt,
                [.. photos[p.Id].Select(ToResponse)], p.Itinerary?.Days.Count ?? 0, whole ? ToBody(p.Itinerary) : null,
                p.LikeCount, p.CommentCount, liked.Contains(p.Id), saved.Contains(p.Id), p.AuthorId == viewer, p.RemovedAt is not null, p.Revision);
        })];
    }

    public static PhotoResponse ToResponse(PostPhoto p) => new(p.Id, p.Width, p.Height, p.Description);

    public static string Name<T>(T value)
        where T : struct, Enum => System.Text.Json.JsonNamingPolicy.CamelCase.ConvertName(value.ToString());

    private static ItineraryBody? ToBody(Itinerary? itinerary) => itinerary is null ? null
        : new([.. itinerary.Days.Select(d => new ItineraryDayBody(d.Title, [.. d.Items.Select(i => new ItineraryItemBody(i.Title, i.Kind, i.Place))]))]);

    private static string Excerpt(string text)
    {
        var cut = text.LastIndexOf(' ', ExcerptLength);
        return string.Concat(text.AsSpan(0, cut > ExcerptLength / 2 ? cut : ExcerptLength).TrimEnd(), "…");
    }
}
