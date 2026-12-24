using Atlas.Modules.Destinations.Persistence;
using Atlas.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Modules.Destinations.Features;

internal sealed class PlaceHistory(DestinationsDbContext db) : IPlaceHistory
{
    public async Task<IReadOnlyList<VisitedMark>> MarkedAsync(Guid userId, CancellationToken cancellationToken) =>
        await db.VisitedPlaces.AsNoTracking().Where(v => v.UserId == userId).OrderBy(v => v.Destination.Slug)
            .Select(v => new VisitedMark(
                new(v.Destination.Slug, v.Destination.Name, new(v.Destination.Country.Code, v.Destination.Country.Name, v.Destination.Country.Continent)),
                v.Year))
            .ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyDictionary<string, PlaceOrigin>> OriginsAsync(IReadOnlyCollection<string> slugs, CancellationToken cancellationToken) =>
        slugs.Count == 0
            ? new Dictionary<string, PlaceOrigin>()
            : await db.Destinations.AsNoTracking().Where(d => slugs.Contains(d.Slug))
                .Select(d => new PlaceOrigin(d.Slug, d.Name, new(d.Country.Code, d.Country.Name, d.Country.Continent)))
                .ToDictionaryAsync(p => p.Slug, cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<CountryRef>> CountriesAsync(CancellationToken cancellationToken) =>
        await db.Countries.AsNoTracking().Select(c => new CountryRef(c.Code, c.Name, c.Continent)).ToListAsync(cancellationToken).ConfigureAwait(false);
}
