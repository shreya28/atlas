using Atlas.Modules.Trips.Domain;
using Atlas.Modules.Trips.Persistence;
using Atlas.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Modules.Trips.Features;

/// <summary>Selects only the columns that may be shared, so that nothing private is even read.</summary>
internal sealed class TripOutlines(TripsDbContext db) : ITripOutlines
{
    public async Task<TripOutline?> ReadAsync(Guid tripId, Guid ownerId, CancellationToken cancellationToken)
    {
        var trip = await db.VisibleTo(ownerId).AsNoTracking()
            .Where(t => t.Id == tripId && t.Members.Any(m => m.UserId == ownerId && m.Role == TripRole.Owner))
            .Select(t => new { t.Title, Slug = t.Stops.Where(s => s.DestinationSlug != null).OrderBy(s => s.Position).Select(s => s.DestinationSlug).FirstOrDefault() })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (trip is null)
        {
            return null;
        }

        var days = await db.Days.AsNoTracking().Where(d => d.TripId == tripId).OrderBy(d => d.Date)
            .Select(d => new { d.Title, Items = d.Activities.OrderBy(a => a.Position).Select(a => new TripOutlineItem(a.Title, a.Kind, a.Place)).ToList() })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return new(trip.Title, trip.Slug, [.. days.Select(d => new TripOutlineDay(d.Title, d.Items))]);
    }
}
