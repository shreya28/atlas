using Atlas.Modules.Trips.Domain;
using Atlas.Modules.Trips.Persistence;
using Atlas.SharedKernel.Contracts;
using Atlas.SharedKernel.Time;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Modules.Trips.Features;

internal sealed class TripHistory(TripsDbContext db, IClock clock) : ITripHistory
{
    public async Task<IReadOnlyList<PastTrip>> CompletedAsync(Guid userId, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        // No time zone is more than a day ahead, so this only narrows. Each trip's own zone decides below.
        var latest = DateOnly.FromDateTime(now.UtcDateTime).AddDays(1);
        var rows = await db.VisibleTo(userId).AsNoTracking()
            .Where(t => t.Status != TripStatus.Cancelled && t.EndDate < latest)
            .OrderBy(t => t.StartDate).ThenBy(t => t.Id)
            .Select(t => new
            {
                t.Id,
                t.Title,
                t.StartDate,
                t.EndDate,
                t.TimeZone,
                People = t.Members.Count,
                Stops = t.Stops.OrderBy(s => s.Position).Select(s => new PastStop(s.DestinationSlug, s.Name, s.Country, s.Latitude, s.Longitude, s.ArriveOn)).ToList(),
            })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return [.. rows.Where(t => t.EndDate < TripRules.TodayIn(t.TimeZone, now)).Select(t => new PastTrip(t.Id, t.Title, t.StartDate, t.EndDate, t.People, t.Stops))];
    }
}
