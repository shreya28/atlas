using Atlas.Modules.Destinations.Persistence;
using Atlas.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Modules.Destinations.Features;

/// <summary>Lets other modules (trips) name and locate a catalogue place without reading this schema.</summary>
internal sealed class PlaceDirectory(DestinationsDbContext db) : IPlaceDirectory
{
    public async Task<PlaceRef?> FindAsync(string slug, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(slug);
        var key = slug.ToLowerInvariant();
        var place = await db.Destinations.AsNoTracking().Include(d => d.Country)
            .SingleOrDefaultAsync(d => d.Slug == key, cancellationToken).ConfigureAwait(false);
        return place is null
            ? null
            : new PlaceRef(place.Slug, place.Name, place.Country.Name, Math.Round(place.Location.Y, 5), Math.Round(place.Location.X, 5), place.Country.Currency);
    }
}
