using Atlas.Modules.Destinations.Domain;
using Atlas.Modules.Destinations.Persistence;
using Atlas.SharedKernel.Messaging;
using Atlas.SharedKernel.Results;
using Atlas.SharedKernel.Time;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Atlas.Modules.Destinations.Features;

// ---------- Saved places (bucket list) ----------

internal sealed record ListSavedPlacesQuery(Guid UserId) : IRequest<IReadOnlyList<SavedPlaceResponse>>;

internal sealed class ListSavedPlacesHandler(DestinationsDbContext db) : IRequestHandler<ListSavedPlacesQuery, IReadOnlyList<SavedPlaceResponse>>
{
    public async Task<Result<IReadOnlyList<SavedPlaceResponse>>> Handle(ListSavedPlacesQuery request, CancellationToken cancellationToken)
    {
        // Bounded by SavedRules.MaxSavedPlaces, so one page is enough.
        var rows = await db.SavedPlaces.AsNoTracking()
            .Include(s => s.Destination).ThenInclude(d => d.Country)
            .Where(s => s.UserId == request.UserId)
            .OrderByDescending(s => s.SavedAt)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.Select(r => new SavedPlaceResponse(CardMapping.ToCard(r.Destination, saved: true), r.SavedAt)).ToList();
    }
}

internal sealed record SavePlaceCommand(Guid UserId, string Slug) : IRequest<Unit>;

internal sealed class SavePlaceHandler(DestinationsDbContext db, IClock clock) : IRequestHandler<SavePlaceCommand, Unit>
{
    public async Task<Result<Unit>> Handle(SavePlaceCommand request, CancellationToken cancellationToken)
    {
        var id = await Lookup.DestinationIdAsync(db, request.Slug, cancellationToken).ConfigureAwait(false);
        if (id is null)
        {
            return DestinationErrors.NotFound;
        }

        if (await db.SavedPlaces.AnyAsync(s => s.UserId == request.UserId && s.DestinationId == id, cancellationToken).ConfigureAwait(false))
        {
            return Unit.Value; // Saving twice is not an error (PUT is idempotent).
        }

        if (await db.SavedPlaces.CountAsync(s => s.UserId == request.UserId, cancellationToken).ConfigureAwait(false) >= SavedRules.MaxSavedPlaces)
        {
            return DestinationErrors.TooManySaved;
        }

        db.SavedPlaces.Add(new SavedPlace { UserId = request.UserId, DestinationId = id.Value, SavedAt = clock.UtcNow });
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // A double click raced the first save: the place is saved, which is what was asked.
        }

        return Unit.Value;
    }
}

internal sealed record UnsavePlaceCommand(Guid UserId, string Slug) : IRequest<Unit>;

internal sealed class UnsavePlaceHandler(DestinationsDbContext db) : IRequestHandler<UnsavePlaceCommand, Unit>
{
    public async Task<Result<Unit>> Handle(UnsavePlaceCommand request, CancellationToken cancellationToken)
    {
        var slug = request.Slug.ToLowerInvariant();
        await db.SavedPlaces.Where(s => s.UserId == request.UserId && s.Destination.Slug == slug)
            .ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        return Unit.Value; // Removing something already gone is not an error.
    }
}

// ---------- Collections ----------

internal sealed record ListCollectionsQuery(Guid UserId) : IRequest<IReadOnlyList<CollectionSummary>>;

internal sealed class ListCollectionsHandler(DestinationsDbContext db) : IRequestHandler<ListCollectionsQuery, IReadOnlyList<CollectionSummary>>
{
    public async Task<Result<IReadOnlyList<CollectionSummary>>> Handle(ListCollectionsQuery request, CancellationToken cancellationToken)
    {
        var list = await db.Collections.AsNoTracking()
            .Where(c => c.OwnerId == request.UserId)
            .OrderByDescending(c => c.UpdatedAt)
            .Select(c => new CollectionSummary(
                c.Id, c.Name, c.Description, c.Items.Count,
                c.Items.OrderBy(i => i.Position).Take(3).Select(i => i.Destination.Name).ToList(),
                c.UpdatedAt))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return list;
    }
}

internal sealed record GetCollectionQuery(Guid UserId, Guid CollectionId) : IRequest<CollectionDetail>;

internal sealed class GetCollectionHandler(DestinationsDbContext db) : IRequestHandler<GetCollectionQuery, CollectionDetail>
{
    public async Task<Result<CollectionDetail>> Handle(GetCollectionQuery request, CancellationToken cancellationToken)
    {
        var collection = await db.Collections.AsNoTracking()
            .Include(c => c.Items).ThenInclude(i => i.Destination).ThenInclude(d => d.Country)
            .SingleOrDefaultAsync(c => c.Id == request.CollectionId && c.OwnerId == request.UserId, cancellationToken).ConfigureAwait(false);
        if (collection is null)
        {
            return DestinationErrors.CollectionNotFound;
        }

        var ids = collection.Items.Select(i => i.DestinationId).ToList();
        var saved = await db.SavedPlaces.Where(s => s.UserId == request.UserId && ids.Contains(s.DestinationId))
            .Select(s => s.DestinationId).ToListAsync(cancellationToken).ConfigureAwait(false);
        return new CollectionDetail(
            collection.Id,
            collection.Name,
            collection.Description,
            [.. collection.Items.OrderBy(i => i.Position).Select(i => CardMapping.ToCard(i.Destination, saved.Contains(i.DestinationId)))],
            collection.CreatedAt,
            collection.UpdatedAt);
    }
}

internal interface ICollectionFields
{
    string? Name { get; }

    string? Description { get; }
}

internal sealed class CollectionFieldsValidator<T> : AbstractValidator<T>
    where T : ICollectionFields
{
    public CollectionFieldsValidator()
    {
        RuleFor(x => x.Name).Must(n => !string.IsNullOrWhiteSpace(n)).WithMessage("Give the collection a name.")
            .MaximumLength(PlaceList.NameMax).WithMessage($"Keep the name under {PlaceList.NameMax} characters.");
        RuleFor(x => x.Description).MaximumLength(PlaceList.DescriptionMax).WithMessage($"Keep the description under {PlaceList.DescriptionMax} characters.");
    }
}

internal sealed record CreateCollectionCommand(Guid UserId, string? Name, string? Description) : IRequest<CollectionDetail>, ICollectionFields;

internal sealed class CreateCollectionValidator : AbstractValidator<CreateCollectionCommand>
{
    public CreateCollectionValidator() => Include(new CollectionFieldsValidator<CreateCollectionCommand>());
}

internal sealed class CreateCollectionHandler(DestinationsDbContext db, IClock clock) : IRequestHandler<CreateCollectionCommand, CollectionDetail>
{
    public async Task<Result<CollectionDetail>> Handle(CreateCollectionCommand request, CancellationToken cancellationToken)
    {
        if (await db.Collections.CountAsync(c => c.OwnerId == request.UserId, cancellationToken).ConfigureAwait(false) >= PlaceList.MaxPerUser)
        {
            return DestinationErrors.TooManyCollections;
        }

        var now = clock.UtcNow;
        var collection = new PlaceList
        {
            Id = Guid.CreateVersion7(),
            OwnerId = request.UserId,
            Name = request.Name!.Trim(),
            Description = Clean(request.Description),
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.Collections.Add(collection);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new CollectionDetail(collection.Id, collection.Name, collection.Description, [], now, now);
    }

    internal static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

internal sealed record UpdateCollectionCommand(Guid UserId, Guid CollectionId, string? Name, string? Description) : IRequest<Unit>, ICollectionFields;

internal sealed class UpdateCollectionValidator : AbstractValidator<UpdateCollectionCommand>
{
    public UpdateCollectionValidator() => Include(new CollectionFieldsValidator<UpdateCollectionCommand>());
}

internal sealed class UpdateCollectionHandler(DestinationsDbContext db, IClock clock) : IRequestHandler<UpdateCollectionCommand, Unit>
{
    public async Task<Result<Unit>> Handle(UpdateCollectionCommand request, CancellationToken cancellationToken)
    {
        var updated = await db.Collections
            .Where(c => c.Id == request.CollectionId && c.OwnerId == request.UserId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(c => c.Name, request.Name!.Trim())
                .SetProperty(c => c.Description, CreateCollectionHandler.Clean(request.Description))
                .SetProperty(c => c.UpdatedAt, clock.UtcNow), cancellationToken).ConfigureAwait(false);
        return updated == 0 ? DestinationErrors.CollectionNotFound : Unit.Value;
    }
}

internal sealed record DeleteCollectionCommand(Guid UserId, Guid CollectionId) : IRequest<Unit>;

internal sealed class DeleteCollectionHandler(DestinationsDbContext db) : IRequestHandler<DeleteCollectionCommand, Unit>
{
    public async Task<Result<Unit>> Handle(DeleteCollectionCommand request, CancellationToken cancellationToken)
    {
        var deleted = await db.Collections.Where(c => c.Id == request.CollectionId && c.OwnerId == request.UserId)
            .ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false); // Items cascade.
        return deleted == 0 ? DestinationErrors.CollectionNotFound : Unit.Value;
    }
}

internal sealed record AddToCollectionCommand(Guid UserId, Guid CollectionId, string Slug) : IRequest<Unit>;

internal sealed class AddToCollectionHandler(DestinationsDbContext db, IClock clock) : IRequestHandler<AddToCollectionCommand, Unit>
{
    public async Task<Result<Unit>> Handle(AddToCollectionCommand request, CancellationToken cancellationToken)
    {
        var collection = await db.Collections.SingleOrDefaultAsync(c => c.Id == request.CollectionId && c.OwnerId == request.UserId, cancellationToken).ConfigureAwait(false);
        if (collection is null)
        {
            return DestinationErrors.CollectionNotFound;
        }

        var id = await Lookup.DestinationIdAsync(db, request.Slug, cancellationToken).ConfigureAwait(false);
        if (id is null)
        {
            return DestinationErrors.NotFound;
        }

        var items = db.CollectionItems.Where(i => i.CollectionId == collection.Id);
        if (await items.AnyAsync(i => i.DestinationId == id, cancellationToken).ConfigureAwait(false))
        {
            return Unit.Value;
        }

        var count = await items.CountAsync(cancellationToken).ConfigureAwait(false);
        if (count >= PlaceList.MaxItems)
        {
            return DestinationErrors.CollectionFull;
        }

        var position = count == 0 ? 0 : await items.MaxAsync(i => i.Position, cancellationToken).ConfigureAwait(false) + 1;
        var now = clock.UtcNow;
        db.CollectionItems.Add(new CollectionItem { CollectionId = collection.Id, DestinationId = id.Value, Position = position, AddedAt = now });
        collection.UpdatedAt = now;
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Added twice at once: it is in the collection, as asked.
        }

        return Unit.Value;
    }
}

internal sealed record RemoveFromCollectionCommand(Guid UserId, Guid CollectionId, string Slug) : IRequest<Unit>;

internal sealed class RemoveFromCollectionHandler(DestinationsDbContext db, IClock clock) : IRequestHandler<RemoveFromCollectionCommand, Unit>
{
    public async Task<Result<Unit>> Handle(RemoveFromCollectionCommand request, CancellationToken cancellationToken)
    {
        var collection = await db.Collections.SingleOrDefaultAsync(c => c.Id == request.CollectionId && c.OwnerId == request.UserId, cancellationToken).ConfigureAwait(false);
        if (collection is null)
        {
            return DestinationErrors.CollectionNotFound;
        }

        var slug = request.Slug.ToLowerInvariant();
        var removed = await db.CollectionItems.Where(i => i.CollectionId == collection.Id && i.Destination.Slug == slug)
            .ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        if (removed > 0)
        {
            collection.UpdatedAt = clock.UtcNow;
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        return Unit.Value;
    }
}

internal static class Lookup
{
    public static async Task<Guid?> DestinationIdAsync(DestinationsDbContext db, string slug, CancellationToken ct)
    {
        var normalized = slug.ToLowerInvariant();
        return await db.Destinations.Where(d => d.Slug == normalized).Select(d => (Guid?)d.Id).SingleOrDefaultAsync(ct).ConfigureAwait(false);
    }
}
