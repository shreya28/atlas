using Atlas.Modules.Trips.Documents;
using Atlas.Modules.Trips.Domain;
using Atlas.Modules.Trips.Persistence;
using Atlas.SharedKernel.Contracts;
using Atlas.SharedKernel.Domain;
using Atlas.SharedKernel.Messaging;
using Atlas.SharedKernel.Results;
using Atlas.SharedKernel.Time;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Modules.Trips.Features;

internal static class TripRules
{
    public const int EarliestYear = 2000;
    public const int LatestYear = 2100;

    /// <summary>IANA ids only (plus UTC), so every client and server reads the same zone.</summary>
    public static bool IsKnownTimeZone(string? id) =>
        id is not null && id.Length <= 64 && (id == "UTC" || id.Contains('/', StringComparison.Ordinal)) && TimeZoneInfo.TryFindSystemTimeZoneById(id, out _);

    public static DateOnly TodayIn(string timeZone, DateTimeOffset utcNow) =>
        TimeZoneInfo.TryFindSystemTimeZoneById(timeZone, out var zone)
            ? DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(utcNow, zone).DateTime)
            : DateOnly.FromDateTime(utcNow.UtcDateTime);

    public static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    public static bool IsSaneDate(DateOnly date) => date.Year is >= EarliestYear and <= LatestYear;

    public static string Phase(Trip trip, DateTimeOffset utcNow) => trip.PhaseOn(TodayIn(trip.TimeZone, utcNow)).ToString().ToLowerInvariant();

    public static void AddDaysFor(TripsDbContext db, Guid tripId, DateOnly from, DateOnly to)
    {
        for (var date = from; date <= to; date = date.AddDays(1))
        {
            db.Days.Add(new ItineraryDay(Ids.New()) { TripId = tripId, Date = date });
        }
    }
}

/// <summary>Rules shared by creating and editing a trip.</summary>
internal static class TripFieldRules
{
    public static void Apply<T>(AbstractValidator<T> v, Func<T, string> title, Func<T, DateOnly> start, Func<T, DateOnly> end, Func<T, string?> notes)
    {
        v.RuleFor(x => title(x)).NotEmpty().WithMessage("Give the trip a name.")
            .MaximumLength(Trip.MaxTitle).WithMessage($"Keep the name under {Trip.MaxTitle} characters.")
            .OverridePropertyName("title");
        v.RuleFor(x => start(x)).Must(TripRules.IsSaneDate).WithMessage("Choose a start date between 2000 and 2100.").OverridePropertyName("startDate");
        v.RuleFor(x => end(x)).Must(TripRules.IsSaneDate).WithMessage("Choose an end date between 2000 and 2100.").OverridePropertyName("endDate");
        v.RuleFor(x => end(x)).GreaterThanOrEqualTo(x => start(x)).WithMessage("The trip ends before it starts.").OverridePropertyName("endDate");
        v.RuleFor(x => end(x).DayNumber - start(x).DayNumber + 1).LessThanOrEqualTo(Trip.MaxDays)
            .WithMessage($"A trip can be up to {Trip.MaxDays} days long.").OverridePropertyName("endDate");
        v.RuleFor(x => notes(x)).MaximumLength(Trip.MaxNotes).OverridePropertyName("notes");
    }
}

// ---- List ----

internal sealed record ListTripsQuery(Guid UserId, string? When) : IRequest<IReadOnlyList<TripSummaryResponse>>;

internal sealed class ListTripsHandler(TripsDbContext db, IClock clock) : IRequestHandler<ListTripsQuery, IReadOnlyList<TripSummaryResponse>>
{
    public async Task<Result<IReadOnlyList<TripSummaryResponse>>> Handle(ListTripsQuery request, CancellationToken cancellationToken)
    {
        var when = (request.When ?? "upcoming").ToLowerInvariant();
        if (when is not ("upcoming" or "past" or "all"))
        {
            return TripErrors.Invalid("when", "Use upcoming, past or all.");
        }

        // Bounded: a person has at most Trip.MaxPerUser trips.
        var rows = await db.VisibleTo(request.UserId).AsNoTracking()
            .Select(t => new
            {
                Trip = t,
                Places = t.Stops.OrderBy(s => s.Position).Select(s => s.Name).ToList(),
                Activities = db.Activities.Count(a => a.TripId == t.Id),
                Role = t.Members.Where(m => m.UserId == request.UserId).Select(m => m.Role).First(),
                People = t.Members.Count,
            })
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        var now = clock.UtcNow;
        var items = rows.Select(r => new
        {
            r.Trip,
            Phase = r.Trip.PhaseOn(TripRules.TodayIn(r.Trip.TimeZone, now)),
            Response = new TripSummaryResponse(
                r.Trip.Id,
                r.Trip.Title,
                r.Trip.StartDate,
                r.Trip.EndDate,
                r.Trip.Status.ToString(),
                TripRules.Phase(r.Trip, now),
                r.Trip.DayCount,
                r.Places,
                r.Activities,
                r.Role.ToString(),
                r.People),
        });

        IEnumerable<TripSummaryResponse> result = when switch
        {
            // Under way first, then soonest.
            "upcoming" => items.Where(i => i.Phase != TripPhase.Past).OrderByDescending(i => i.Phase == TripPhase.Ongoing).ThenBy(i => i.Trip.StartDate).ThenBy(i => i.Trip.Title, StringComparer.Ordinal).Select(i => i.Response),
            "past" => items.Where(i => i.Phase == TripPhase.Past).OrderByDescending(i => i.Trip.StartDate).ThenBy(i => i.Trip.Title, StringComparer.Ordinal).Select(i => i.Response),
            _ => items.OrderByDescending(i => i.Trip.StartDate).Select(i => i.Response),
        };
        return result.ToList();
    }
}

// ---- Create ----

internal sealed record CreateTripCommand(Guid UserId, CreateTripRequest Body) : IRequest<CreatedResponse>;

internal sealed class CreateTripValidator : AbstractValidator<CreateTripCommand>
{
    public CreateTripValidator()
    {
        TripFieldRules.Apply<CreateTripCommand>(this, x => x.Body.Title, x => x.Body.StartDate, x => x.Body.EndDate, x => x.Body.Notes);
        RuleFor(x => x.Body.TimeZone).Must(TripRules.IsKnownTimeZone).When(x => x.Body.TimeZone is not null)
            .WithMessage("Choose a time zone from the list.").OverridePropertyName("timeZone");
        RuleFor(x => x.Body.Currency).Matches("^[A-Z]{3}$").When(x => x.Body.Currency is not null)
            .WithMessage("Use a three-letter currency code, such as INR.").OverridePropertyName("currency");
        RuleFor(x => x.Body.Places!.Count).LessThanOrEqualTo(TripStop.MaxPerTrip).When(x => x.Body.Places is not null)
            .WithMessage($"Add up to {TripStop.MaxPerTrip} places.").OverridePropertyName("places");
    }
}

internal sealed class CreateTripHandler(TripsDbContext db, IPlaceDirectory places, IClock clock) : IRequestHandler<CreateTripCommand, CreatedResponse>
{
    public async Task<Result<CreatedResponse>> Handle(CreateTripCommand request, CancellationToken cancellationToken)
    {
        var body = request.Body;
        if (await db.Members.CountAsync(m => m.UserId == request.UserId && m.Role == TripRole.Owner, cancellationToken).ConfigureAwait(false) >= Trip.MaxPerUser)
        {
            return TripErrors.TooManyTrips;
        }

        var stops = new List<PlaceRef>();
        foreach (var slug in (body.Places ?? []).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var place = await places.FindAsync(slug, cancellationToken).ConfigureAwait(false);
            if (place is null)
            {
                return TripErrors.UnknownPlace;
            }

            stops.Add(place);
        }

        var trip = new Trip(Ids.New())
        {
            OwnerId = request.UserId,
            Title = body.Title.Trim(),
            StartDate = body.StartDate,
            EndDate = body.EndDate,
            TimeZone = body.TimeZone ?? "UTC",
            Currency = body.Currency ?? stops.Select(s => s.Currency).FirstOrDefault(c => c is not null) ?? "INR",
            Notes = TripRules.Clean(body.Notes),
        };
        trip.Members.Add(new TripMember { TripId = trip.Id, UserId = request.UserId, Role = TripRole.Owner, JoinedAt = clock.UtcNow });
        for (var i = 0; i < stops.Count; i++)
        {
            var p = stops[i];
            trip.Stops.Add(new TripStop(Ids.New())
            {
                TripId = trip.Id,
                DestinationSlug = p.Slug,
                Name = p.Name,
                Country = p.CountryName,
                Latitude = p.Latitude,
                Longitude = p.Longitude,
                Position = i,
            });
        }

        db.Trips.Add(trip);
        TripRules.AddDaysFor(db, trip.Id, trip.StartDate, trip.EndDate);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new CreatedResponse(trip.Id);
    }
}

// ---- Read ----

internal sealed record GetTripQuery(Guid UserId, Guid TripId) : IRequest<TripDetailResponse>;

internal sealed class GetTripHandler(TripsDbContext db, IClock clock) : IRequestHandler<GetTripQuery, TripDetailResponse>
{
    public async Task<Result<TripDetailResponse>> Handle(GetTripQuery request, CancellationToken cancellationToken)
    {
        var trip = await db.VisibleTo(request.UserId).AsNoTracking().AsSplitQuery()
            .Include(t => t.Members.Where(m => m.UserId == request.UserId))
            .Include(t => t.Stops)
            .Include(t => t.Days).ThenInclude(d => d.Activities)
            .Include(t => t.Stays)
            .Include(t => t.Transport)
            .SingleOrDefaultAsync(t => t.Id == request.TripId, cancellationToken).ConfigureAwait(false);
        if (trip is null)
        {
            return TripErrors.NotFound;
        }

        var counts = await db.Trips.Where(t => t.Id == trip.Id)
            .Select(t => new
            {
                Counts = new TripCounts(t.Documents.Count(d => d.IsShared || d.UploadedBy == request.UserId), t.Packing.Count, t.Packing.Count(p => p.IsPacked), t.Reminders.Count(r => r.UserId == request.UserId)),
                People = t.Members.Count,
            })
            .SingleAsync(cancellationToken).ConfigureAwait(false);

        var days = trip.Days.OrderBy(d => d.Date).Select(d => new DayResponse(
            d.Id,
            d.Date,
            d.Date.DayNumber - trip.StartDate.DayNumber + 1,
            d.Title,
            d.Notes,
            d.Version,
            d.Activities.OrderBy(a => a.Position).Select(ToResponse).ToList())).ToList();

        return new TripDetailResponse(
            trip.Id,
            trip.Title,
            trip.StartDate,
            trip.EndDate,
            trip.TimeZone,
            trip.Currency,
            trip.Status.ToString(),
            TripRules.Phase(trip, clock.UtcNow),
            trip.Notes,
            trip.Version,
            trip.Members.Single().Role.ToString(),
            trip.Days.SelectMany(d => d.Activities).Sum(a => a.EstimatedCost ?? 0),
            trip.Stops.OrderBy(s => s.Position).Select(s => new TripStopResponse(s.Id, s.DestinationSlug, s.Name, s.Country, s.Latitude, s.Longitude, s.ArriveOn, s.DepartOn)).ToList(),
            days,
            trip.Stays.OrderBy(s => s.CheckIn).ThenBy(s => s.Name, StringComparer.Ordinal).Select(StayMapping.ToResponse).ToList(),
            trip.Transport.OrderBy(l => l.DepartLocal).Select(TransportMapping.ToResponse).ToList(),
            counts.Counts,
            counts.People);
    }

    internal static ActivityResponse ToResponse(Activity a) =>
        new(a.Id, a.Title, a.Kind, a.StartTime, a.EndTime, a.Place, a.EstimatedCost, a.BookingReference, a.Notes, a.Version);
}

// ---- Update ----

internal sealed record UpdateTripCommand(Guid UserId, Guid TripId, UpdateTripRequest Body) : IRequest<Unit>;

internal sealed class UpdateTripValidator : AbstractValidator<UpdateTripCommand>
{
    public UpdateTripValidator()
    {
        TripFieldRules.Apply<UpdateTripCommand>(this, x => x.Body.Title, x => x.Body.StartDate, x => x.Body.EndDate, x => x.Body.Notes);
        RuleFor(x => x.Body.TimeZone).Must(TripRules.IsKnownTimeZone).WithMessage("Choose a time zone from the list.").OverridePropertyName("timeZone");
        RuleFor(x => x.Body.Currency).Matches("^[A-Z]{3}$").WithMessage("Use a three-letter currency code, such as INR.").OverridePropertyName("currency");
        RuleFor(x => x.Body.Status).IsEnumName(typeof(TripStatus), caseSensitive: false).WithMessage("Use Planning, Booked or Cancelled.").OverridePropertyName("status");
    }
}

internal sealed class UpdateTripHandler(TripsDbContext db) : IRequestHandler<UpdateTripCommand, Unit>
{
    public async Task<Result<Unit>> Handle(UpdateTripCommand request, CancellationToken cancellationToken)
    {
        var body = request.Body;
        var trip = await db.EditableBy(request.UserId).SingleOrDefaultAsync(t => t.Id == request.TripId, cancellationToken).ConfigureAwait(false);
        if (trip is null)
        {
            return TripErrors.NotFound;
        }

        if (trip.Version != body.Version)
        {
            return TripErrors.Changed;
        }

        if (body.StartDate != trip.StartDate || body.EndDate != trip.EndDate)
        {
            var moved = await MoveDatesAsync(trip, body.StartDate, body.EndDate, cancellationToken).ConfigureAwait(false);
            if (moved is not null)
            {
                return moved;
            }
        }

        trip.Title = body.Title.Trim();
        trip.TimeZone = body.TimeZone;
        trip.Currency = body.Currency;
        trip.Status = Enum.Parse<TripStatus>(body.Status, ignoreCase: true);
        trip.Notes = TripRules.Clean(body.Notes);
        db.Entry(trip).Property(t => t.Version).OriginalValue = body.Version;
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

    /// <summary>
    /// Same length, new start: everything planned moves with the trip. Otherwise days are added or trimmed at the
    /// ends, and a day that would disappear must be empty first, so nothing is lost silently.
    /// </summary>
    private async Task<Error?> MoveDatesAsync(Trip trip, DateOnly start, DateOnly end, CancellationToken ct)
    {
        var days = await db.Days.Where(d => d.TripId == trip.Id).ToListAsync(ct).ConfigureAwait(false);
        var newLength = end.DayNumber - start.DayNumber + 1;
        var shift = start.DayNumber - trip.StartDate.DayNumber;

        if (newLength == trip.DayCount)
        {
            foreach (var day in days)
            {
                day.Date = day.Date.AddDays(shift);
            }

            var stops = await db.Stops.Where(s => s.TripId == trip.Id).ToListAsync(ct).ConfigureAwait(false);
            foreach (var stop in stops)
            {
                stop.ArriveOn = stop.ArriveOn?.AddDays(shift);
                stop.DepartOn = stop.DepartOn?.AddDays(shift);
            }
        }
        else
        {
            var removed = days.Where(d => d.Date < start || d.Date > end).ToList();
            var removedIds = removed.Select(d => d.Id).ToList();
            var withPlans = await db.Activities.Where(a => removedIds.Contains(a.DayId)).Select(a => a.DayId).Distinct()
                .ToListAsync(ct).ConfigureAwait(false);
            var inUse = removed.Where(d => withPlans.Contains(d.Id) || d.Title is not null || d.Notes is not null).Select(d => d.Date).Order().ToList();
            if (inUse.Count > 0)
            {
                return TripErrors.DaysInUse(inUse);
            }

            db.Days.RemoveRange(removed);
            var kept = days.Except(removed).Select(d => d.Date).ToHashSet();
            for (var date = start; date <= end; date = date.AddDays(1))
            {
                if (!kept.Contains(date))
                {
                    db.Days.Add(new ItineraryDay(Ids.New()) { TripId = trip.Id, Date = date });
                }
            }
        }

        trip.StartDate = start;
        trip.EndDate = end;
        return null;
    }
}

// ---- Delete ----

internal sealed record DeleteTripCommand(Guid UserId, Guid TripId) : IRequest<Unit>;

internal sealed class DeleteTripHandler(TripsDbContext db, DocumentStore documents, IEnumerable<ITripDataOwner> dataOwners, IPeople people, INotifier notifier) : IRequestHandler<DeleteTripCommand, Unit>
{
    public async Task<Result<Unit>> Handle(DeleteTripCommand request, CancellationToken cancellationToken)
    {
        // Only the owner deletes a trip.
        var trip = await db.Trips.AsNoTracking().Where(t => t.Id == request.TripId && t.Members.Any(m => m.UserId == request.UserId && m.Role == TripRole.Owner))
            .Select(t => new { t.Title, Others = t.Members.Where(m => m.UserId != request.UserId).Select(m => m.UserId).ToList() })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (trip is null)
        {
            return TripErrors.NotFound;
        }

        // Files first: if this fails, the trip is still there to delete again, and no private file is left behind unseen.
        await documents.DeleteTripAsync(request.TripId, cancellationToken).ConfigureAwait(false);
        foreach (var owner in dataOwners)
        {
            await owner.DeleteForTripsAsync([request.TripId], cancellationToken).ConfigureAwait(false);
        }

        await db.Trips.Where(t => t.Id == request.TripId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        if (trip.Others.Count > 0)
        {
            var name = (await people.NamesAsync([request.UserId], cancellationToken).ConfigureAwait(false)).GetValueOrDefault(request.UserId) ?? "The owner";
            await notifier.NotifyAsync(trip.Others, new("trip.deleted", $"{name} deleted “{trip.Title}”.", null, request.UserId), cancellationToken).ConfigureAwait(false);
        }

        return Unit.Value;
    }
}
