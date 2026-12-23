using Atlas.Modules.Community.Domain;
using Atlas.Modules.Community.Persistence;
using Atlas.SharedKernel.Contracts;
using Atlas.SharedKernel.Domain;
using Atlas.SharedKernel.Messaging;
using Atlas.SharedKernel.Results;
using Atlas.SharedKernel.Time;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Modules.Community.Features;

/// <summary>Collections of one person (<paramref name="OwnerId"/>), or everyone's public ones. Newest first.</summary>
internal sealed record ListCollectionsQuery(Guid? ViewerId, Guid? OwnerId, string? Cursor) : IRequest<CollectionPage>;

internal sealed class ListCollectionsHandler(CommunityDbContext db, CommunityAccess access) : IRequestHandler<ListCollectionsQuery, CollectionPage>
{
    private const int PageSize = 24;

    public async Task<Result<CollectionPage>> Handle(ListCollectionsQuery request, CancellationToken cancellationToken)
    {
        if (!Cursor.TryParse(request.Cursor, Cursor.Newest, out var from))
        {
            return Cursor.Invalid;
        }

        var wanted = request.OwnerId is { } owner ? access.Collections(request.ViewerId).Where(c => c.OwnerId == owner) : db.Collections.Where(c => c.Audience == Audience.Public && c.RemovedAt == null);
        var page = await wanted.AsNoTracking()
            .Where(c => EF.Functions.LessThan(ValueTuple.Create(c.CreatedAt, c.Id), ValueTuple.Create(from.At, from.Id)))
            .OrderByDescending(c => c.CreatedAt).ThenByDescending(c => c.Id).Take(PageSize + 1)
            .Select(c => new { Collection = c, Items = db.CollectionItems.Count(i => i.CollectionId == c.Id) })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var people = await access.ShownAsync(page.Select(p => p.Collection.OwnerId), request.ViewerId, cancellationToken).ConfigureAwait(false);
        return new CollectionPage(
            [.. page.Take(PageSize).Where(p => people.ContainsKey(p.Collection.OwnerId)).Select(p => CollectionMapper.ToSummary(p.Collection, p.Items, people[p.Collection.OwnerId], request.ViewerId))],
            page.Count > PageSize ? new Cursor(page[PageSize - 1].Collection.CreatedAt, page[PageSize - 1].Collection.Id).ToString() : null);
    }
}

internal static class CollectionMapper
{
    public static CollectionSummary ToSummary(SharedList c, int items, PublicPerson owner, Guid? viewer) =>
        new(c.Id, c.Title, c.Description, PostReader.Name(c.Audience), CommunityAccess.Tag(owner), items, c.OwnerId == viewer, c.RemovedAt is not null);
}

internal sealed record GetCollectionQuery(Guid CollectionId, Guid? ViewerId) : IRequest<CollectionResponse>;

internal sealed class GetCollectionHandler(CommunityDbContext db, CommunityAccess access, PostReader reader) : IRequestHandler<GetCollectionQuery, CollectionResponse>
{
    public async Task<Result<CollectionResponse>> Handle(GetCollectionQuery request, CancellationToken cancellationToken)
    {
        var viewer = request.ViewerId;
        var collection = await access.Collections(viewer).AsNoTracking().SingleOrDefaultAsync(c => c.Id == request.CollectionId, cancellationToken).ConfigureAwait(false);
        if (collection is null || (await access.ShownAsync([collection.OwnerId], viewer, cancellationToken).ConfigureAwait(false)).GetValueOrDefault(collection.OwnerId) is not { } owner)
        {
            return CommunityErrors.NotFound;
        }

        var items = await db.CollectionItems.AsNoTracking().Where(i => i.CollectionId == collection.Id).OrderBy(i => i.AddedAt).ThenBy(i => i.Id).ToListAsync(cancellationToken).ConfigureAwait(false);
        var ids = items.Select(i => i.PostId).OfType<Guid>().ToList();
        // A collection opens nothing: each post in it is shown only to those who could see it anyway.
        var posts = await access.Posts(viewer).AsNoTracking().Where(p => ids.Contains(p.Id)).ToListAsync(cancellationToken).ConfigureAwait(false);
        var authors = await access.ShownAsync(posts.Select(p => p.AuthorId), viewer, cancellationToken).ConfigureAwait(false);
        var shown = (await reader.ToResponsesAsync([.. posts.Where(p => authors.ContainsKey(p.AuthorId))], authors, viewer, false, cancellationToken).ConfigureAwait(false)).ToDictionary(p => p.Id);
        var visible = items.Where(i => i.PostId is null || shown.ContainsKey(i.PostId.Value))
            .Select(i => new CollectionItemResponse(i.Id, i.PlaceSlug is null ? null : new(i.PlaceSlug, i.PlaceName!, i.PlaceCountry), i.PostId is { } p ? shown[p] : null)).ToList();
        return new CollectionResponse(CollectionMapper.ToSummary(collection, items.Count, owner, viewer), visible, items.Count - visible.Count, collection.Version);
    }
}

internal sealed record SaveCollectionCommand(Guid UserId, Guid? CollectionId, SaveCollectionRequest Body) : IRequest<SavedResponse>;

internal sealed class SaveCollectionValidator : AbstractValidator<SaveCollectionCommand>
{
    public SaveCollectionValidator()
    {
        RuleFor(x => x.Body.Title).Must(t => !string.IsNullOrWhiteSpace(t)).WithMessage("Give it a title.").MaximumLength(SharedList.MaxTitle).WithMessage($"Use up to {SharedList.MaxTitle} characters.");
        RuleFor(x => x.Body.Description).MaximumLength(SharedList.MaxDescription).WithMessage($"Use up to {SharedList.MaxDescription} characters.");
        RuleFor(x => x.Body.Audience).IsEnumName(typeof(Audience), caseSensitive: false).WithMessage("Choose who can see it.");
        RuleFor(x => x.Body.Places).Must(p => p is null || p.Count <= SharedList.MaxItems).WithMessage($"Add up to {SharedList.MaxItems} places.");
        RuleFor(x => x.Body.Version).NotNull().When(x => x.CollectionId is not null).WithMessage("Send the version you read.");
    }
}

internal sealed class SaveCollectionHandler(CommunityDbContext db, CommunityAccess access, IPlaceDirectory places, IClock clock) : IRequestHandler<SaveCollectionCommand, SavedResponse>
{
    public async Task<Result<SavedResponse>> Handle(SaveCollectionCommand request, CancellationToken cancellationToken)
    {
        var audience = Enum.Parse<Audience>(request.Body.Audience, ignoreCase: true);
        if (audience != Audience.Private && await access.CheckMemberAsync(request.UserId, cancellationToken).ConfigureAwait(false) is { } refused)
        {
            return refused;
        }

        SharedList? collection;
        if (request.CollectionId is { } id)
        {
            collection = await db.Collections.SingleOrDefaultAsync(c => c.Id == id && c.OwnerId == request.UserId, cancellationToken).ConfigureAwait(false);
            if (collection is null)
            {
                return CommunityErrors.NotFound;
            }

            if (collection.Version != request.Body.Version)
            {
                return CommunityErrors.Changed;
            }
        }
        else
        {
            if (await db.Collections.CountAsync(c => c.OwnerId == request.UserId, cancellationToken).ConfigureAwait(false) >= SharedList.MaxPerPerson)
            {
                return CommunityErrors.TooMany;
            }

            collection = new(Ids.New()) { OwnerId = request.UserId, Title = "" };
            db.Collections.Add(collection);
            foreach (var slug in (request.Body.Places ?? []).Distinct(StringComparer.Ordinal))
            {
                if (await places.FindAsync(slug, cancellationToken).ConfigureAwait(false) is not { } place)
                {
                    return CommunityErrors.Invalid("places", "One of the places isn’t in the catalogue any more.");
                }

                db.CollectionItems.Add(new(Ids.New()) { CollectionId = collection.Id, PlaceSlug = place.Slug, PlaceName = place.Name, PlaceCountry = place.CountryName, AddedAt = clock.UtcNow });
            }
        }

        collection.Title = request.Body.Title.Trim();
        collection.Description = string.IsNullOrWhiteSpace(request.Body.Description) ? null : request.Body.Description.Trim();
        collection.Audience = audience;
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            return CommunityErrors.Changed;
        }

        return new SavedResponse(collection.Id);
    }
}

internal sealed record DeleteCollectionCommand(Guid UserId, Guid CollectionId) : IRequest<Unit>;

internal sealed class DeleteCollectionHandler(CommunityDbContext db) : IRequestHandler<DeleteCollectionCommand, Unit>
{
    public async Task<Result<Unit>> Handle(DeleteCollectionCommand request, CancellationToken cancellationToken) =>
        await db.Collections.Where(c => c.Id == request.CollectionId && c.OwnerId == request.UserId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false) == 0 ? CommunityErrors.NotFound : Unit.Value;
}

internal sealed record AddCollectionItemCommand(Guid UserId, Guid CollectionId, AddCollectionItemRequest Body) : IRequest<Unit>;

internal sealed class AddCollectionItemHandler(CommunityDbContext db, CommunityAccess access, IPlaceDirectory places, IClock clock) : IRequestHandler<AddCollectionItemCommand, Unit>
{
    public async Task<Result<Unit>> Handle(AddCollectionItemCommand request, CancellationToken cancellationToken)
    {
        if (request.Body.PlaceSlug is null == request.Body.PostId is null)
        {
            return CommunityErrors.Invalid("placeSlug", "Choose one place or one post.");
        }

        if (!await db.Collections.AnyAsync(c => c.Id == request.CollectionId && c.OwnerId == request.UserId, cancellationToken).ConfigureAwait(false))
        {
            return CommunityErrors.NotFound;
        }

        if (await db.CollectionItems.CountAsync(i => i.CollectionId == request.CollectionId, cancellationToken).ConfigureAwait(false) >= SharedList.MaxItems)
        {
            return CommunityErrors.TooMany;
        }

        PlaceRef? place = null;
        if (request.Body.PlaceSlug is { } slug)
        {
            if ((place = await places.FindAsync(slug, cancellationToken).ConfigureAwait(false)) is null)
            {
                return CommunityErrors.Invalid("placeSlug", "Choose a place from the list.");
            }
        }
        else if (await access.FindPostAsync(request.Body.PostId!.Value, request.UserId, cancellationToken).ConfigureAwait(false) is null)
        {
            return CommunityErrors.NotFound;
        }

        // Adding what is already there changes nothing.
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO community.collection_items (id, collection_id, place_slug, place_name, place_country, post_id, added_at)
            VALUES ({Ids.New()}, {request.CollectionId}, {place?.Slug}, {place?.Name}, {place?.CountryName}, {request.Body.PostId}, {clock.UtcNow})
            ON CONFLICT DO NOTHING
            """, cancellationToken).ConfigureAwait(false);
        return Unit.Value;
    }
}

internal sealed record RemoveCollectionItemCommand(Guid UserId, Guid CollectionId, Guid ItemId) : IRequest<Unit>;

internal sealed class RemoveCollectionItemHandler(CommunityDbContext db) : IRequestHandler<RemoveCollectionItemCommand, Unit>
{
    public async Task<Result<Unit>> Handle(RemoveCollectionItemCommand request, CancellationToken cancellationToken)
    {
        await db.CollectionItems.Where(i => i.Id == request.ItemId && i.CollectionId == request.CollectionId && db.Collections.Any(c => c.Id == i.CollectionId && c.OwnerId == request.UserId))
            .ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        return Unit.Value;
    }
}
