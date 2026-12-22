using Atlas.Modules.Destinations.Domain;
using Atlas.Modules.Destinations.Persistence;
using Atlas.SharedKernel.Messaging;
using Atlas.SharedKernel.Results;
using Atlas.SharedKernel.Time;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Atlas.Modules.Destinations.Features;

internal sealed record ListVisitedPlacesQuery(Guid UserId) : IRequest<IReadOnlyList<VisitedPlaceResponse>>;

internal sealed class ListVisitedPlacesHandler(DestinationsDbContext db) : IRequestHandler<ListVisitedPlacesQuery, IReadOnlyList<VisitedPlaceResponse>>
{
    public async Task<Result<IReadOnlyList<VisitedPlaceResponse>>> Handle(ListVisitedPlacesQuery request, CancellationToken cancellationToken)
    {
        // Bounded by VisitedPlace.MaxPerUser. Most recent trips first; undated ones after, newest marked first.
        var rows = await db.VisitedPlaces.AsNoTracking()
            .Include(v => v.Destination).ThenInclude(d => d.Country)
            .Where(v => v.UserId == request.UserId)
            .OrderByDescending(v => v.Year.HasValue).ThenByDescending(v => v.Year).ThenByDescending(v => v.MarkedAt)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var saved = await db.SavedPlaces.Where(s => s.UserId == request.UserId).Select(s => s.DestinationId)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var savedSet = saved.ToHashSet();
        return rows.Select(r => new VisitedPlaceResponse(CardMapping.ToCard(r.Destination, savedSet.Contains(r.DestinationId)), r.Year, r.MarkedAt)).ToList();
    }
}

internal sealed record MarkVisitedCommand(Guid UserId, string Slug, int? Year) : IRequest<Unit>;

internal sealed class MarkVisitedValidator : AbstractValidator<MarkVisitedCommand>
{
    public MarkVisitedValidator(IClock clock) =>
        RuleFor(x => x.Year)
            .InclusiveBetween(VisitedPlace.EarliestYear, clock.UtcNow.Year)
            .When(x => x.Year is not null)
            .WithMessage($"Year is between {VisitedPlace.EarliestYear} and this year.");
}

internal sealed class MarkVisitedHandler(DestinationsDbContext db, IClock clock) : IRequestHandler<MarkVisitedCommand, Unit>
{
    public async Task<Result<Unit>> Handle(MarkVisitedCommand request, CancellationToken cancellationToken)
    {
        var id = await Lookup.DestinationIdAsync(db, request.Slug, cancellationToken).ConfigureAwait(false);
        if (id is null)
        {
            return DestinationErrors.NotFound;
        }

        var year = (short?)request.Year;
        var existing = await db.VisitedPlaces.SingleOrDefaultAsync(v => v.UserId == request.UserId && v.DestinationId == id, cancellationToken).ConfigureAwait(false);
        if (existing is not null)
        {
            existing.Year = year; // PUT replaces the year; marking again is not an error.
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return Unit.Value;
        }

        if (await db.VisitedPlaces.CountAsync(v => v.UserId == request.UserId, cancellationToken).ConfigureAwait(false) >= VisitedPlace.MaxPerUser)
        {
            return DestinationErrors.TooManyVisited;
        }

        db.VisitedPlaces.Add(new VisitedPlace { UserId = request.UserId, DestinationId = id.Value, Year = year, MarkedAt = clock.UtcNow });
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // A double click raced the first request: the place is marked, which is what was asked.
        }

        return Unit.Value;
    }
}

internal sealed record UnmarkVisitedCommand(Guid UserId, string Slug) : IRequest<Unit>;

internal sealed class UnmarkVisitedHandler(DestinationsDbContext db) : IRequestHandler<UnmarkVisitedCommand, Unit>
{
    public async Task<Result<Unit>> Handle(UnmarkVisitedCommand request, CancellationToken cancellationToken)
    {
        var slug = request.Slug.ToLowerInvariant();
        await db.VisitedPlaces.Where(v => v.UserId == request.UserId && v.Destination.Slug == slug)
            .ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        return Unit.Value;
    }
}
