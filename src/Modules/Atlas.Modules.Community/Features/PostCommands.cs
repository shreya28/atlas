using Atlas.Modules.Community.Domain;
using Atlas.Modules.Community.Persistence;
using Atlas.Modules.Community.Photos;
using Atlas.SharedKernel.Contracts;
using Atlas.SharedKernel.Domain;
using Atlas.SharedKernel.Messaging;
using Atlas.SharedKernel.Results;
using Atlas.SharedKernel.Time;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Modules.Community.Features;

internal sealed record SavePostCommand(Guid UserId, Guid? PostId, SavePostRequest Body) : IRequest<SavedResponse>;

internal sealed class SavePostValidator : AbstractValidator<SavePostCommand>
{
    private static readonly string[] ItemKinds = ["sight", "food", "experience", "travel", "rest", "other"];

    public SavePostValidator()
    {
        RuleFor(x => x.Body.Kind).IsEnumName(typeof(PostKind), caseSensitive: false).WithMessage("Choose a post, a guide or an itinerary.");
        RuleFor(x => x.Body.Audience).IsEnumName(typeof(Audience), caseSensitive: false).WithMessage("Choose who can see it.");
        RuleFor(x => x.Body.Title).MaximumLength(Post.MaxTitle).WithMessage($"Use up to {Post.MaxTitle} characters.")
            .Must(t => !string.IsNullOrWhiteSpace(t)).When(x => !Is(x, PostKind.Post), ApplyConditionTo.CurrentValidator).WithMessage("Give it a title.");
        RuleFor(x => x.Body.Body)
            .Must((x, b) => (b?.Length ?? 0) <= (Is(x, PostKind.Post) ? Post.MaxShortBody : Post.MaxBody)).WithMessage(x => $"Use up to {(Is(x, PostKind.Post) ? Post.MaxShortBody : Post.MaxBody)} characters.")
            .Must(b => !string.IsNullOrWhiteSpace(b)).When(x => Is(x, PostKind.Guide) || (Is(x, PostKind.Post) && x.Body.Photos is not { Count: > 0 }), ApplyConditionTo.CurrentValidator).WithMessage("Write something first.");
        RuleFor(x => x.Body.Photos).Must(p => p is null || p.Count <= Post.MaxPhotos).WithMessage($"Add up to {Post.MaxPhotos} photos.")
            .Must(p => p is null || p.All(x => x is not null && x.Id is null != x.MediaId is null)).WithMessage("Choose the photos again.")
            .Must(p => p is null || p.All(x => (x?.Description?.Length ?? 0) <= PostPhoto.MaxDescription)).WithMessage($"Use up to {PostPhoto.MaxDescription} characters to describe a photo.");
        RuleFor(x => x.Body.Itinerary).Must(IsComplete).When(x => Is(x, PostKind.Itinerary)).WithMessage("Add at least one thing to do, and give everything a name.");
        RuleFor(x => x.Body.Revision).NotNull().When(x => x.PostId is not null).WithMessage("Send the revision you read.");
    }

    private static bool Is(SavePostCommand x, PostKind kind) => string.Equals(x.Body.Kind, kind.ToString(), StringComparison.OrdinalIgnoreCase);

    private static bool IsComplete(ItineraryBody? body) => body?.Days is { Count: > 0 and <= Itinerary.MaxDays } days
        && days.All(d => d is not null) && days.Any(d => d.Items is { Count: > 0 })
        && days.All(d => (d.Title?.Length ?? 0) <= Post.MaxTitle && d.Items is { Count: <= Itinerary.MaxItemsPerDay } items
            && items.All(i => i is not null && !string.IsNullOrWhiteSpace(i.Title) && i.Title.Length <= Post.MaxTitle && (i.Place?.Length ?? 0) <= 200 && ItemKinds.Contains(i.Kind)));
}

internal sealed class SavePostHandler(CommunityDbContext db, CommunityAccess access, IPlaceDirectory places, IPhotoLibrary library, PostPhotoStore store, IClock clock) : IRequestHandler<SavePostCommand, SavedResponse>
{
    public async Task<Result<SavedResponse>> Handle(SavePostCommand request, CancellationToken cancellationToken)
    {
        if (await access.CheckMemberAsync(request.UserId, cancellationToken).ConfigureAwait(false) is { } refused)
        {
            return refused;
        }

        var body = request.Body;
        var kind = Enum.Parse<PostKind>(body.Kind, ignoreCase: true);
        PlaceRef? place = null;
        if (body.PlaceSlug is { Length: > 0 } slug && (place = await places.FindAsync(slug, cancellationToken).ConfigureAwait(false)) is null)
        {
            return CommunityErrors.Invalid("placeSlug", "Choose a place from the list.");
        }

        var now = clock.UtcNow;
        Post? post;
        if (request.PostId is { } id)
        {
            post = await db.Posts.Include(p => p.Photos).SingleOrDefaultAsync(p => p.Id == id && p.AuthorId == request.UserId, cancellationToken).ConfigureAwait(false);
            if (post is null || post.Kind != kind)
            {
                return CommunityErrors.NotFound;
            }

            if (post.Revision != body.Revision)
            {
                return CommunityErrors.Changed;
            }

            post.Revision++;
        }
        else
        {
            var since = now.AddDays(-1);
            if (await db.Posts.CountAsync(p => p.AuthorId == request.UserId && p.CreatedAt > since, cancellationToken).ConfigureAwait(false) >= Post.MaxPerDay)
            {
                return CommunityErrors.TooMany;
            }

            post = new(Ids.New()) { AuthorId = request.UserId, Kind = kind, Body = "", CreatedAt = now, PublishedAt = now };
            db.Posts.Add(post);
        }

        var audience = Enum.Parse<Audience>(body.Audience, ignoreCase: true);
        if (post.Audience == Audience.Private && audience != Audience.Private)
        {
            post.PublishedAt = now; // Otherwise a draft of last month would be published where nobody looks.
        }
        else if (request.PostId is not null)
        {
            post.EditedAt = now;
        }

        post.Audience = audience;
        post.Title = kind == PostKind.Post ? null : Clean(body.Title);
        post.Body = body.Body?.Trim() ?? "";
        post.PlaceSlug = place?.Slug;
        post.PlaceName = place?.Name;
        post.Itinerary = kind != PostKind.Itinerary ? null : new()
        {
            Days = [.. body.Itinerary!.Days.Select(d => new ItineraryDay
            {
                Title = Clean(d.Title),
                Items = [.. d.Items.Select(i => new ItineraryItem { Title = i.Title.Trim(), Kind = i.Kind, Place = Clean(i.Place) })],
            })],
        };

        var copied = new List<Guid>();
        var saved = false;
        try
        {
            var gone = await PhotosAsync(post, body.Photos ?? [], copied, cancellationToken).ConfigureAwait(false);
            if (!gone.IsSuccess)
            {
                return gone.Error;
            }

            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            saved = true;
            foreach (var photo in gone.Value)
            {
                await store.DeleteAsync(request.UserId, photo, CancellationToken.None).ConfigureAwait(false);
            }

            return new SavedResponse(post.Id);
        }
        catch (DbUpdateConcurrencyException)
        {
            return CommunityErrors.Changed;
        }
        finally
        {
            foreach (var photo in saved ? [] : copied)
            {
                await store.DeleteAsync(request.UserId, photo, CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Puts the chosen photos in the post, copying the new ones. Returns those that are no longer in it.</summary>
    private async Task<Result<IReadOnlyList<Guid>>> PhotosAsync(Post post, IReadOnlyList<PhotoChoice> chosen, List<Guid> copied, CancellationToken ct)
    {
        var before = post.Photos.ToDictionary(p => p.Id);
        var kept = new HashSet<Guid>();
        var position = 0;
        foreach (var choice in chosen)
        {
            if (choice.Id is { } id)
            {
                if (!before.TryGetValue(id, out var photo) || !kept.Add(id))
                {
                    return CommunityErrors.Invalid("photos", "One of the photos isn’t there any more.");
                }

                photo.Position = position++;
                photo.Description = Clean(choice.Description);
                continue;
            }

            var own = await library.OpenAsync(post.AuthorId, choice.MediaId!.Value, ct).ConfigureAwait(false);
            if (own is null)
            {
                return CommunityErrors.Invalid("photos", "One of the photos isn’t there any more.");
            }

            await using (own.ConfigureAwait(false))
            {
                var copy = new PostPhoto(Ids.New()) { PostId = post.Id, Position = position++, Width = own.Width, Height = own.Height, Description = Clean(choice.Description) };
                copied.Add(copy.Id);
                await store.SaveAsync(post.AuthorId, copy.Id, PostPhotoStore.Photo, own.Photo, ct).ConfigureAwait(false);
                await store.SaveAsync(post.AuthorId, copy.Id, PostPhotoStore.Thumbnail, own.Thumbnail, ct).ConfigureAwait(false);
                db.Photos.Add(copy);
            }
        }

        var gone = before.Values.Where(p => !kept.Contains(p.Id)).ToList();
        db.Photos.RemoveRange(gone);
        return gone.Select(p => p.Id).ToList();
    }

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}

internal sealed record DeletePostCommand(Guid UserId, Guid PostId) : IRequest<Unit>;

internal sealed class DeletePostHandler(CommunityDbContext db, PostPhotoStore store) : IRequestHandler<DeletePostCommand, Unit>
{
    public async Task<Result<Unit>> Handle(DeletePostCommand request, CancellationToken cancellationToken)
    {
        var photos = await db.Photos.Where(p => p.PostId == request.PostId && db.Posts.Any(x => x.Id == p.PostId && x.AuthorId == request.UserId)).Select(p => p.Id).ToListAsync(cancellationToken).ConfigureAwait(false);
        if (await db.Posts.Where(p => p.Id == request.PostId && p.AuthorId == request.UserId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false) == 0)
        {
            return CommunityErrors.NotFound;
        }

        foreach (var photo in photos)
        {
            await store.DeleteAsync(request.UserId, photo, CancellationToken.None).ConfigureAwait(false);
        }

        return Unit.Value;
    }
}

internal sealed record LikePostCommand(Guid UserId, Guid PostId, bool Like) : IRequest<Unit>;

internal sealed class LikePostHandler(CommunityDbContext db, CommunityAccess access, IClock clock) : IRequestHandler<LikePostCommand, Unit>
{
    public async Task<Result<Unit>> Handle(LikePostCommand request, CancellationToken cancellationToken)
    {
        if (request.Like && await access.FindPostAsync(request.PostId, request.UserId, cancellationToken).ConfigureAwait(false) is null)
        {
            return CommunityErrors.NotFound;
        }

        // The like and the count in one statement, so that they can't disagree and asking twice counts once.
        await (request.Like
            ? db.Database.ExecuteSqlAsync($"""
                WITH changed AS (INSERT INTO community.likes (post_id, user_id, created_at) VALUES ({request.PostId}, {request.UserId}, {clock.UtcNow}) ON CONFLICT DO NOTHING RETURNING post_id)
                UPDATE community.posts SET like_count = like_count + 1 WHERE id IN (SELECT post_id FROM changed)
                """, cancellationToken)
            : db.Database.ExecuteSqlAsync($"""
                WITH changed AS (DELETE FROM community.likes WHERE post_id = {request.PostId} AND user_id = {request.UserId} RETURNING post_id)
                UPDATE community.posts SET like_count = like_count - 1 WHERE id IN (SELECT post_id FROM changed)
                """, cancellationToken)).ConfigureAwait(false);
        return Unit.Value;
    }
}

internal sealed record KeepPostCommand(Guid UserId, Guid PostId, bool Keep) : IRequest<Unit>;

internal sealed class KeepPostHandler(CommunityDbContext db, CommunityAccess access, IClock clock) : IRequestHandler<KeepPostCommand, Unit>
{
    public async Task<Result<Unit>> Handle(KeepPostCommand request, CancellationToken cancellationToken)
    {
        if (!request.Keep)
        {
            await db.SavedPosts.Where(s => s.UserId == request.UserId && s.PostId == request.PostId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
            return Unit.Value;
        }

        if (await access.FindPostAsync(request.PostId, request.UserId, cancellationToken).ConfigureAwait(false) is null)
        {
            return CommunityErrors.NotFound;
        }

        await db.Database.ExecuteSqlAsync($"INSERT INTO community.saved_posts (user_id, post_id, created_at) VALUES ({request.UserId}, {request.PostId}, {clock.UtcNow}) ON CONFLICT DO NOTHING", cancellationToken).ConfigureAwait(false);
        return Unit.Value;
    }
}

internal sealed record CopyItineraryCommand(Guid UserId, Guid PostId, CopyItineraryRequest Body) : IRequest<SavedResponse>;

internal sealed class CopyItineraryValidator : AbstractValidator<CopyItineraryCommand>
{
    public CopyItineraryValidator()
    {
        RuleFor(x => x.Body.Title).Must(t => !string.IsNullOrWhiteSpace(t)).WithMessage("Give the trip a title.").MaximumLength(Post.MaxTitle).WithMessage($"Use up to {Post.MaxTitle} characters.");
        RuleFor(x => x.Body.Currency).Matches("^[A-Z]{3}$").WithMessage("Choose a currency.");
    }
}

/// <summary>Makes a private trip of one's own out of a shared itinerary. The author isn't told, and later edits don't reach it.</summary>
internal sealed class CopyItineraryHandler(CommunityAccess access, ITripDrafts trips) : IRequestHandler<CopyItineraryCommand, SavedResponse>
{
    public async Task<Result<SavedResponse>> Handle(CopyItineraryCommand request, CancellationToken cancellationToken)
    {
        if (await access.FindPostAsync(request.PostId, request.UserId, cancellationToken).ConfigureAwait(false) is not { Itinerary: { } plan } post)
        {
            return CommunityErrors.NotFound;
        }

        var made = await trips.CreateAsync(request.UserId, new(
            request.Body.Title.Trim(), request.Body.StartDate, request.Body.Currency, post.PlaceSlug, null,
            [.. plan.Days.Select(d => new TripDraftDay(d.Title, [.. d.Items.Select(i => new TripDraftActivity(i.Title, i.Kind, null, null, i.Place, null, null))]))]), cancellationToken).ConfigureAwait(false);
        return made.IsSuccess ? new SavedResponse(made.Value) : made.Error;
    }
}
