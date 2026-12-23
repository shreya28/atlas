using Atlas.Modules.Trips.Domain;
using Atlas.Modules.Trips.Persistence;
using Atlas.SharedKernel.Contracts;
using Atlas.SharedKernel.Domain;
using Atlas.SharedKernel.Messaging;
using Atlas.SharedKernel.Results;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Modules.Trips.Features;

// ---- Places on the route ----

internal sealed record AddStopCommand(Guid UserId, Guid TripId, StopRequest Body) : IRequest<TripStopResponse>;

internal sealed record UpdateStopCommand(Guid UserId, Guid TripId, Guid StopId, StopRequest Body) : IRequest<Unit>;

internal sealed class StopValidator : AbstractValidator<AddStopCommand>
{
    public StopValidator()
    {
        RuleFor(x => x.Body).Must(b => !string.IsNullOrWhiteSpace(b.Slug) ^ !string.IsNullOrWhiteSpace(b.Name))
            .WithMessage("Choose a place from the catalogue or type a name, not both.").OverridePropertyName("name");
        RuleFor(x => x.Body.Name).MaximumLength(100);
        StopDates.Apply(this, x => x.Body);
    }
}

internal sealed class UpdateStopValidator : AbstractValidator<UpdateStopCommand>
{
    public UpdateStopValidator()
    {
        RuleFor(x => x.Body.Name).MaximumLength(100);
        StopDates.Apply(this, x => x.Body);
    }
}

internal static class StopDates
{
    public static void Apply<T>(AbstractValidator<T> v, Func<T, StopRequest> body)
    {
        v.RuleFor(x => body(x).ArriveOn!.Value).Must(TripRules.IsSaneDate).When(x => body(x).ArriveOn is not null).OverridePropertyName("arriveOn");
        v.RuleFor(x => body(x).DepartOn!.Value).Must(TripRules.IsSaneDate).When(x => body(x).DepartOn is not null).OverridePropertyName("departOn");
        v.RuleFor(x => body(x).DepartOn).GreaterThanOrEqualTo(x => body(x).ArriveOn)
            .When(x => body(x).ArriveOn is not null && body(x).DepartOn is not null)
            .WithMessage("You leave before you arrive.").OverridePropertyName("departOn");
    }
}

internal sealed class AddStopHandler(TripsDbContext db, IPlaceDirectory places) : IRequestHandler<AddStopCommand, TripStopResponse>
{
    public async Task<Result<TripStopResponse>> Handle(AddStopCommand request, CancellationToken cancellationToken)
    {
        if (!await db.CanEditAsync(request.UserId, request.TripId, cancellationToken).ConfigureAwait(false))
        {
            return TripErrors.NotFound;
        }

        var count = await db.Stops.CountAsync(s => s.TripId == request.TripId, cancellationToken).ConfigureAwait(false);
        if (count >= TripStop.MaxPerTrip)
        {
            return TripErrors.StopsFull;
        }

        var body = request.Body;
        var stop = new TripStop(Ids.New()) { TripId = request.TripId, Name = body.Name?.Trim() ?? string.Empty, ArriveOn = body.ArriveOn, DepartOn = body.DepartOn, Position = count };
        if (body.Slug is not null)
        {
            var place = await places.FindAsync(body.Slug, cancellationToken).ConfigureAwait(false);
            if (place is null)
            {
                return TripErrors.UnknownPlace;
            }

            stop.DestinationSlug = place.Slug;
            stop.Name = place.Name;
            stop.Country = place.CountryName;
            stop.Latitude = place.Latitude;
            stop.Longitude = place.Longitude;
        }

        db.Stops.Add(stop);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new TripStopResponse(stop.Id, stop.DestinationSlug, stop.Name, stop.Country, stop.Latitude, stop.Longitude, stop.ArriveOn, stop.DepartOn);
    }
}

internal sealed class UpdateStopHandler(TripsDbContext db) : IRequestHandler<UpdateStopCommand, Unit>
{
    public async Task<Result<Unit>> Handle(UpdateStopCommand request, CancellationToken cancellationToken)
    {
        var stop = await db.Stops
            .Where(s => s.Id == request.StopId && s.TripId == request.TripId && db.EditableBy(request.UserId).Any(t => t.Id == s.TripId))
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (stop is null)
        {
            return TripErrors.ItemNotFound;
        }

        // A catalogue place keeps the catalogue's name; a typed place can be renamed.
        if (stop.DestinationSlug is null && !string.IsNullOrWhiteSpace(request.Body.Name))
        {
            stop.Name = request.Body.Name.Trim();
        }

        stop.ArriveOn = request.Body.ArriveOn;
        stop.DepartOn = request.Body.DepartOn;
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Unit.Value;
    }
}

internal sealed record RemoveStopCommand(Guid UserId, Guid TripId, Guid StopId) : IRequest<Unit>;

internal sealed class RemoveStopHandler(TripsDbContext db) : IRequestHandler<RemoveStopCommand, Unit>
{
    public async Task<Result<Unit>> Handle(RemoveStopCommand request, CancellationToken cancellationToken)
    {
        await db.Stops
            .Where(s => s.Id == request.StopId && s.TripId == request.TripId && db.EditableBy(request.UserId).Any(t => t.Id == s.TripId))
            .ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        return Unit.Value;
    }
}

internal sealed record ReorderStopsCommand(Guid UserId, Guid TripId, IReadOnlyList<Guid> Ids) : IRequest<Unit>;

internal sealed class ReorderStopsHandler(TripsDbContext db) : IRequestHandler<ReorderStopsCommand, Unit>
{
    public async Task<Result<Unit>> Handle(ReorderStopsCommand request, CancellationToken cancellationToken)
    {
        if (!await db.CanEditAsync(request.UserId, request.TripId, cancellationToken).ConfigureAwait(false))
        {
            return TripErrors.NotFound;
        }

        var stops = await db.Stops.Where(s => s.TripId == request.TripId).ToListAsync(cancellationToken).ConfigureAwait(false);
        if (!Reordering.TryApply(stops, s => s.Id, request.Ids, (s, i) => s.Position = i))
        {
            return TripErrors.ReorderMismatch;
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Unit.Value;
    }
}

internal static class Reordering
{
    /// <summary>Applies a new order only when the ids are exactly the current items, each once; anything else means the list changed meanwhile.</summary>
    public static bool TryApply<T>(IReadOnlyList<T> items, Func<T, Guid> id, IReadOnlyList<Guid>? order, Action<T, int> setPosition)
    {
        if (order is null || order.Count != items.Count || order.Distinct().Count() != order.Count)
        {
            return false;
        }

        var byId = items.ToDictionary(id);
        if (!order.All(byId.ContainsKey))
        {
            return false;
        }

        for (var i = 0; i < order.Count; i++)
        {
            setPosition(byId[order[i]], i);
        }

        return true;
    }
}

// ---- Days ----

internal sealed record UpdateDayCommand(Guid UserId, Guid TripId, DateOnly Date, DayRequest Body) : IRequest<Unit>;

internal sealed class UpdateDayValidator : AbstractValidator<UpdateDayCommand>
{
    public UpdateDayValidator()
    {
        RuleFor(x => x.Body.Title).MaximumLength(ItineraryDay.MaxTitle);
        RuleFor(x => x.Body.Notes).MaximumLength(2000);
    }
}

internal sealed class UpdateDayHandler(TripsDbContext db) : IRequestHandler<UpdateDayCommand, Unit>
{
    public async Task<Result<Unit>> Handle(UpdateDayCommand request, CancellationToken cancellationToken)
    {
        var day = await db.Days
            .Where(d => d.TripId == request.TripId && d.Date == request.Date && db.EditableBy(request.UserId).Any(t => t.Id == d.TripId))
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (day is null)
        {
            return await db.CanEditAsync(request.UserId, request.TripId, cancellationToken).ConfigureAwait(false)
                ? TripErrors.Invalid("date", "That date is not part of this trip.")
                : TripErrors.NotFound;
        }

        if (request.Body.Version is { } read && read != day.Version)
        {
            return TripErrors.Changed;
        }

        day.Title = TripRules.Clean(request.Body.Title);
        day.Notes = TripRules.Clean(request.Body.Notes);
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            return TripErrors.Changed;
        }

        return Unit.Value;
    }
}

// ---- Activities ----

internal sealed record AddActivityCommand(Guid UserId, Guid TripId, ActivityRequest Body) : IRequest<ActivityResponse>;

internal sealed record UpdateActivityCommand(Guid UserId, Guid TripId, Guid ActivityId, ActivityRequest Body) : IRequest<ActivityResponse>;

internal static class ActivityRules
{
    public static void Apply<T>(AbstractValidator<T> v, Func<T, ActivityRequest> body)
    {
        v.RuleFor(x => body(x).Title).NotEmpty().WithMessage("Say what you’re planning.").MaximumLength(Activity.MaxTitle).OverridePropertyName("title");
        v.RuleFor(x => body(x).Kind).Must(k => ActivityKinds.All.Contains(k)).WithMessage("Choose a kind from the list.").OverridePropertyName("kind");
        v.RuleFor(x => body(x).EndTime).GreaterThan(x => body(x).StartTime)
            .When(x => body(x).StartTime is not null && body(x).EndTime is not null)
            .WithMessage("It ends before it starts.").OverridePropertyName("endTime");
        v.RuleFor(x => body(x).EstimatedCost).InclusiveBetween(0, 10_000_000).When(x => body(x).EstimatedCost is not null)
            .WithMessage("Enter a cost of 0 or more.").OverridePropertyName("estimatedCost");
        v.RuleFor(x => body(x).Place).MaximumLength(200).OverridePropertyName("place");
        v.RuleFor(x => body(x).BookingReference).MaximumLength(100).OverridePropertyName("bookingReference");
        v.RuleFor(x => body(x).Notes).MaximumLength(2000).OverridePropertyName("notes");
    }

    public static void Copy(ActivityRequest from, Activity to)
    {
        to.Title = from.Title.Trim();
        to.Kind = from.Kind;
        to.StartTime = from.StartTime;
        to.EndTime = from.EndTime;
        to.Place = TripRules.Clean(from.Place);
        to.EstimatedCost = from.EstimatedCost is null ? null : decimal.Round(from.EstimatedCost.Value, 2);
        to.BookingReference = TripRules.Clean(from.BookingReference);
        to.Notes = TripRules.Clean(from.Notes);
    }
}

internal sealed class AddActivityValidator : AbstractValidator<AddActivityCommand>
{
    public AddActivityValidator() => ActivityRules.Apply(this, x => x.Body);
}

internal sealed class UpdateActivityValidator : AbstractValidator<UpdateActivityCommand>
{
    public UpdateActivityValidator()
    {
        ActivityRules.Apply(this, x => x.Body);
        RuleFor(x => x.Body.Version).NotNull().WithMessage("Reload the trip and try again.");
    }
}

internal sealed class AddActivityHandler(TripsDbContext db) : IRequestHandler<AddActivityCommand, ActivityResponse>
{
    public async Task<Result<ActivityResponse>> Handle(AddActivityCommand request, CancellationToken cancellationToken)
    {
        var day = await DayLookup.EditableDayAsync(db, request.UserId, request.TripId, request.Body.Date, cancellationToken).ConfigureAwait(false);
        if (day.Error is not null)
        {
            return day.Error;
        }

        var count = await db.Activities.CountAsync(a => a.DayId == day.Id, cancellationToken).ConfigureAwait(false);
        if (count >= Activity.MaxPerDay)
        {
            return TripErrors.DayFull;
        }

        var activity = new Activity(Ids.New()) { TripId = request.TripId, DayId = day.Id, Title = string.Empty, Kind = ActivityKinds.Other, Position = count };
        ActivityRules.Copy(request.Body, activity);
        db.Activities.Add(activity);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return GetTripHandler.ToResponse(activity);
    }
}

internal sealed class UpdateActivityHandler(TripsDbContext db) : IRequestHandler<UpdateActivityCommand, ActivityResponse>
{
    public async Task<Result<ActivityResponse>> Handle(UpdateActivityCommand request, CancellationToken cancellationToken)
    {
        var activity = await db.Activities.Include(a => a.Day)
            .Where(a => a.Id == request.ActivityId && a.TripId == request.TripId && db.EditableBy(request.UserId).Any(t => t.Id == a.TripId))
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (activity is null)
        {
            return TripErrors.ItemNotFound;
        }

        if (activity.Version != request.Body.Version)
        {
            return TripErrors.Changed;
        }

        // Moving to another day puts it at the end of that day.
        if (activity.Day.Date != request.Body.Date)
        {
            var day = await DayLookup.EditableDayAsync(db, request.UserId, request.TripId, request.Body.Date, cancellationToken).ConfigureAwait(false);
            if (day.Error is not null)
            {
                return day.Error;
            }

            var count = await db.Activities.CountAsync(a => a.DayId == day.Id, cancellationToken).ConfigureAwait(false);
            if (count >= Activity.MaxPerDay)
            {
                return TripErrors.DayFull;
            }

            activity.DayId = day.Id;
            activity.Position = count;
        }

        ActivityRules.Copy(request.Body, activity);
        db.Entry(activity).Property(a => a.Version).OriginalValue = request.Body.Version!.Value;
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            return TripErrors.Changed;
        }

        return GetTripHandler.ToResponse(activity);
    }
}

internal static class DayLookup
{
    public static async Task<(Guid Id, Error? Error)> EditableDayAsync(TripsDbContext db, Guid userId, Guid tripId, DateOnly date, CancellationToken ct)
    {
        var window = await db.EditableWindowAsync(userId, tripId, ct).ConfigureAwait(false);
        if (window is null)
        {
            return (Guid.Empty, TripErrors.NotFound);
        }

        if (!window.Contains(date))
        {
            return (Guid.Empty, TripErrors.Invalid("date", "Choose a day within the trip’s dates."));
        }

        var id = await db.Days.Where(d => d.TripId == tripId && d.Date == date).Select(d => d.Id).SingleAsync(ct).ConfigureAwait(false);
        return (id, null);
    }
}

internal sealed record RemoveActivityCommand(Guid UserId, Guid TripId, Guid ActivityId) : IRequest<Unit>;

internal sealed class RemoveActivityHandler(TripsDbContext db) : IRequestHandler<RemoveActivityCommand, Unit>
{
    public async Task<Result<Unit>> Handle(RemoveActivityCommand request, CancellationToken cancellationToken)
    {
        await db.Activities
            .Where(a => a.Id == request.ActivityId && a.TripId == request.TripId && db.EditableBy(request.UserId).Any(t => t.Id == a.TripId))
            .ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        return Unit.Value;
    }
}

internal sealed record ReorderDayCommand(Guid UserId, Guid TripId, DateOnly Date, IReadOnlyList<Guid> Ids) : IRequest<Unit>;

internal sealed class ReorderDayHandler(TripsDbContext db) : IRequestHandler<ReorderDayCommand, Unit>
{
    public async Task<Result<Unit>> Handle(ReorderDayCommand request, CancellationToken cancellationToken)
    {
        var day = await DayLookup.EditableDayAsync(db, request.UserId, request.TripId, request.Date, cancellationToken).ConfigureAwait(false);
        if (day.Error is not null)
        {
            return day.Error;
        }

        var activities = await db.Activities.Where(a => a.DayId == day.Id).ToListAsync(cancellationToken).ConfigureAwait(false);
        if (!Reordering.TryApply(activities, a => a.Id, request.Ids, (a, i) => a.Position = i))
        {
            return TripErrors.ReorderMismatch;
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Unit.Value;
    }
}
