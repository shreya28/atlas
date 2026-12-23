using Atlas.Modules.Trips.Domain;
using Atlas.Modules.Trips.Persistence;
using Atlas.SharedKernel.Contracts;
using Atlas.SharedKernel.Domain;
using Atlas.SharedKernel.Messaging;
using Atlas.SharedKernel.Results;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Modules.Trips.Features;

/// <summary>Turns a planner draft into a trip, through the same rules as a trip made by hand. All or nothing.</summary>
internal sealed class TripDrafts(TripsDbContext db, ISender sender) : ITripDrafts
{
    public async Task<Result<Guid>> CreateAsync(Guid userId, TripDraft draft, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(draft);
        if (draft.Days.Any(d => d.Activities.Count > Activity.MaxPerDay)) return TripErrors.DayFull;

        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync<Result<Guid>>(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            var created = await sender.Send(
                new CreateTripCommand(userId, new CreateTripRequest(draft.Title, draft.StartDate, draft.StartDate.AddDays(draft.Days.Count - 1), draft.TimeZone, draft.Currency, null, draft.PlaceSlug is { } place ? [place] : [])),
                cancellationToken).ConfigureAwait(false);
            if (!created.IsSuccess) return created.Error;

            var tripId = created.Value.Id;
            var days = await db.Days.Where(d => d.TripId == tripId).OrderBy(d => d.Date).ToListAsync(cancellationToken).ConfigureAwait(false);
            for (var i = 0; i < days.Count; i++)
            {
                days[i].Title = TripRules.Clean(draft.Days[i].Title);
                var position = 0;
                foreach (var a in draft.Days[i].Activities)
                {
                    db.Activities.Add(new Activity(Ids.New())
                    {
                        TripId = tripId,
                        DayId = days[i].Id,
                        Title = a.Title,
                        Kind = ActivityKinds.All.Contains(a.Kind) ? a.Kind : ActivityKinds.Other,
                        StartTime = a.StartTime,
                        EndTime = a.EndTime,
                        Place = TripRules.Clean(a.Place),
                        EstimatedCost = a.EstimatedCost,
                        Notes = TripRules.Clean(a.Notes),
                        Position = position++,
                    });
                }
            }

            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return tripId;
        }).ConfigureAwait(false);
    }

    public Task<bool> ExistsAsync(Guid userId, Guid tripId, CancellationToken cancellationToken) =>
        db.VisibleTo(userId).AnyAsync(t => t.Id == tripId, cancellationToken);
}
