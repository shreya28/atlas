using Atlas.Modules.Destinations.Domain;
using Atlas.Modules.Destinations.Persistence;
using Atlas.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Modules.Destinations.Features;

/// <summary>Lets other modules (trips, planner) name, locate and describe a catalogue place without reading this schema.</summary>
internal sealed class PlaceDirectory(DestinationsDbContext db) : IPlaceDirectory
{
    private const int MaxSights = 60;

    public async Task<PlaceRef?> FindAsync(string slug, CancellationToken cancellationToken) =>
        await LoadAsync(slug, cancellationToken).ConfigureAwait(false) is { } place ? Ref(place) : null;

    public async Task<PlaceGuide?> GuideAsync(string slug, CancellationToken cancellationToken)
    {
        if (await LoadAsync(slug, cancellationToken).ConfigureAwait(false) is not { } place) return null;
        var sights = await db.Attractions.AsNoTracking().Where(a => a.DestinationId == place.Id)
            .OrderBy(a => a.Rank).ThenBy(a => a.Name).Take(MaxSights)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return new PlaceGuide(
            Ref(place),
            place.Summary,
            [.. place.BestMonths.Select(m => (int)m)],
            [.. sights.Select(a => new SightRef(a.Name, a.Kind, a.Description, Math.Round(a.Location.Y, 5), Math.Round(a.Location.X, 5)))]);
    }

    private Task<Destination?> LoadAsync(string slug, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(slug);
        var key = slug.ToLowerInvariant();
        return db.Destinations.AsNoTracking().Include(d => d.Country).SingleOrDefaultAsync(d => d.Slug == key, cancellationToken);
    }

    private static PlaceRef Ref(Destination place) =>
        new(place.Slug, place.Name, place.Country.Name, Math.Round(place.Location.Y, 5), Math.Round(place.Location.X, 5), place.Country.Currency);
}
