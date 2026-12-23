using Atlas.Modules.Trips.Domain;
using Atlas.Modules.Trips.Persistence;
using Atlas.Modules.Trips.Sharing;
using Atlas.SharedKernel.Contracts;
using Atlas.SharedKernel.Messaging;
using Atlas.SharedKernel.Results;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Modules.Trips.Features;

/// <summary>Reads only the columns the assistant may see, and changes the plan through the same commands as the trip page.</summary>
internal sealed class TripWorkspace(TripsDbContext db, ISender sender, ITripAudience audience, ILiveUpdates live) : ITripWorkspace
{
    public async Task<TripSnapshot?> ReadAsync(Guid userId, Guid tripId, CancellationToken cancellationToken)
    {
        var trip = await db.VisibleTo(userId).AsNoTracking().Where(t => t.Id == tripId)
            .Select(t => new
            {
                t.Title,
                t.StartDate,
                t.EndDate,
                t.Currency,
                People = t.Members.Count,
                CanEdit = t.Members.Any(m => m.UserId == userId && m.Role != TripRole.Viewer),
                Stops = t.Stops.OrderBy(s => s.Position).Select(s => new TripSnapshotStop(s.DestinationSlug, s.Name, s.Country, s.ArriveOn, s.DepartOn)).ToList(),
            })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (trip is null)
        {
            return null;
        }

        var days = await db.Days.AsNoTracking().Where(d => d.TripId == tripId).OrderBy(d => d.Date)
            .Select(d => new
            {
                d.Date,
                d.Title,
                Items = d.Activities.OrderBy(a => a.Position)
                    .Select(a => new { a.Id, a.Version, a.Title, a.Kind, a.StartTime, a.EndTime, a.Place, a.EstimatedCost }).ToList(),
            })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return new(trip.Title, trip.StartDate, trip.EndDate, trip.Currency, trip.People, trip.CanEdit, trip.Stops, [.. days.Select(d => new TripSnapshotDay(
            d.Date,
            d.Title,
            [.. d.Items.Select(a => new TripSnapshotItem(new(a.Id, a.Version), new(d.Date, a.Title, a.Kind, a.StartTime, a.EndTime, a.Place, a.EstimatedCost)))]))]);
    }

    public async Task<Result<Unit>> ChangeAsync(Guid userId, Guid tripId, TripItemRef? item, TripItemPlan? plan, CancellationToken cancellationToken)
    {
        string? booking = null, notes = null;
        if (item is not null)
        {
            var now = await db.Activities.AsNoTracking()
                .Where(a => a.Id == item.Id && a.TripId == tripId && db.EditableBy(userId).Any(t => t.Id == a.TripId))
                .Select(a => new { a.Version, a.BookingReference, a.Notes }).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
            if (now is null)
            {
                return TripErrors.ItemNotFound;
            }

            if (now.Version != item.Version)
            {
                return TripErrors.Changed;
            }

            (booking, notes) = (now.BookingReference, now.Notes);
        }

        Error? error;
        if (plan is null)
        {
            error = item is null ? TripErrors.ItemNotFound : await RunAsync(new RemoveActivityCommand(userId, tripId, item.Id)).ConfigureAwait(false);
        }
        else
        {
            var body = new ActivityRequest(plan.Date, plan.Title, plan.Kind, plan.StartTime, plan.EndTime, plan.Place, plan.EstimatedCost, booking, notes, item?.Version);
            error = item is null
                ? await RunAsync(new AddActivityCommand(userId, tripId, body)).ConfigureAwait(false)
                : await RunAsync(new UpdateActivityCommand(userId, tripId, item.Id, body)).ConfigureAwait(false);
        }

        if (error is not null)
        {
            return error;
        }

        await live.SendAsync(await audience.MembersAsync(tripId, cancellationToken).ConfigureAwait(false), TripAreas.ChangedEvent, new { tripId, area = "trip" }).ConfigureAwait(false);
        return Unit.Value;

        async Task<Error?> RunAsync<T>(IRequest<T> command)
        {
            var result = await sender.Send(command, cancellationToken).ConfigureAwait(false);
            return result.IsSuccess ? null : result.Error;
        }
    }
}
