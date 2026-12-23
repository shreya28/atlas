using Atlas.Modules.Trips.Domain;
using Atlas.Modules.Trips.Persistence;
using Atlas.SharedKernel.Domain;
using Atlas.SharedKernel.Messaging;
using Atlas.SharedKernel.Results;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Modules.Trips.Features;

// Stays and journeys hold booking references only. There is deliberately no field for card or payment details.

internal static class StayMapping
{
    public static StayResponse ToResponse(Stay s) =>
        new(s.Id, s.Name, s.Address, s.CheckIn, s.CheckOut, s.CheckOut.DayNumber - s.CheckIn.DayNumber, s.BookingReference, s.Notes, s.Version);
}

internal static class TransportMapping
{
    public static TransportResponse ToResponse(TransportLeg l) =>
        new(l.Id, l.Mode, l.FromPlace, l.ToPlace, l.DepartLocal, l.ArriveLocal, l.Carrier, l.BookingReference, l.Notes, l.Version);
}

// ---- Stays ----

internal sealed record SaveStayCommand(Guid UserId, Guid TripId, Guid? StayId, StayRequest Body) : IRequest<StayResponse>;

internal sealed class SaveStayValidator : AbstractValidator<SaveStayCommand>
{
    public SaveStayValidator()
    {
        RuleFor(x => x.Body.Name).NotEmpty().WithMessage("Name the place you’re staying.").MaximumLength(120);
        RuleFor(x => x.Body.Address).MaximumLength(300);
        RuleFor(x => x.Body.CheckIn).Must(TripRules.IsSaneDate).WithMessage("Choose a check-in date between 2000 and 2100.");
        RuleFor(x => x.Body.CheckOut).GreaterThan(x => x.Body.CheckIn).WithMessage("Check-out is after check-in.");
        RuleFor(x => x.Body.CheckOut.DayNumber - x.Body.CheckIn.DayNumber).LessThanOrEqualTo(Trip.MaxDays)
            .WithMessage($"A stay can be up to {Trip.MaxDays} nights.").OverridePropertyName("checkOut");
        RuleFor(x => x.Body.BookingReference).MaximumLength(100);
        RuleFor(x => x.Body.Notes).MaximumLength(2000);
    }
}

internal sealed class SaveStayHandler(TripsDbContext db) : IRequestHandler<SaveStayCommand, StayResponse>
{
    public async Task<Result<StayResponse>> Handle(SaveStayCommand request, CancellationToken cancellationToken)
    {
        if (!await db.CanEditAsync(request.UserId, request.TripId, cancellationToken).ConfigureAwait(false))
        {
            return TripErrors.NotFound;
        }

        Stay? stay;
        if (request.StayId is { } id)
        {
            stay = await db.Stays.SingleOrDefaultAsync(s => s.Id == id && s.TripId == request.TripId, cancellationToken).ConfigureAwait(false);
            if (stay is null)
            {
                return TripErrors.ItemNotFound;
            }

            if (request.Body.Version is { } read && read != stay.Version)
            {
                return TripErrors.Changed;
            }
        }
        else
        {
            if (await db.Stays.CountAsync(s => s.TripId == request.TripId, cancellationToken).ConfigureAwait(false) >= Stay.MaxPerTrip)
            {
                return TripErrors.StaysFull;
            }

            stay = new Stay(Ids.New()) { TripId = request.TripId, Name = string.Empty };
            db.Stays.Add(stay);
        }

        var body = request.Body;
        stay.Name = body.Name.Trim();
        stay.Address = TripRules.Clean(body.Address);
        stay.CheckIn = body.CheckIn;
        stay.CheckOut = body.CheckOut;
        stay.BookingReference = TripRules.Clean(body.BookingReference);
        stay.Notes = TripRules.Clean(body.Notes);
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            return TripErrors.Changed;
        }

        return StayMapping.ToResponse(stay);
    }
}

internal sealed record RemoveStayCommand(Guid UserId, Guid TripId, Guid StayId) : IRequest<Unit>;

internal sealed class RemoveStayHandler(TripsDbContext db) : IRequestHandler<RemoveStayCommand, Unit>
{
    public async Task<Result<Unit>> Handle(RemoveStayCommand request, CancellationToken cancellationToken)
    {
        await db.Stays
            .Where(s => s.Id == request.StayId && s.TripId == request.TripId && db.EditableBy(request.UserId).Any(t => t.Id == s.TripId))
            .ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        return Unit.Value;
    }
}

// ---- Journeys ----

internal sealed record SaveTransportCommand(Guid UserId, Guid TripId, Guid? LegId, TransportRequest Body) : IRequest<TransportResponse>;

internal sealed class SaveTransportValidator : AbstractValidator<SaveTransportCommand>
{
    public SaveTransportValidator()
    {
        RuleFor(x => x.Body.Mode).Must(m => TransportModes.All.Contains(m)).WithMessage("Choose how you’re travelling.");
        RuleFor(x => x.Body.FromPlace).NotEmpty().WithMessage("Say where the journey starts.").MaximumLength(120);
        RuleFor(x => x.Body.ToPlace).NotEmpty().WithMessage("Say where the journey ends.").MaximumLength(120);
        RuleFor(x => DateOnly.FromDateTime(x.Body.DepartLocal)).Must(TripRules.IsSaneDate)
            .WithMessage("Choose a departure between 2000 and 2100.").OverridePropertyName("departLocal");

        // Local times at each end: across time zones an arrival can read earlier than the departure, but not by more than a day,
        // and no journey here lasts longer than a week.
        RuleFor(x => x.Body.ArriveLocal!.Value).Must((x, arrive) => arrive >= x.Body.DepartLocal.AddDays(-1) && arrive <= x.Body.DepartLocal.AddDays(7))
            .When(x => x.Body.ArriveLocal is not null)
            .WithMessage("Check the arrival time: it should be within a week after departure.").OverridePropertyName("arriveLocal");
        RuleFor(x => x.Body.DepartLocal.Kind).Equal(DateTimeKind.Unspecified)
            .WithMessage("Send the local time without a time zone, such as 2027-01-05T09:30.").OverridePropertyName("departLocal");
        RuleFor(x => x.Body.ArriveLocal!.Value.Kind).Equal(DateTimeKind.Unspecified).When(x => x.Body.ArriveLocal is not null)
            .WithMessage("Send the local time without a time zone, such as 2027-01-05T09:30.").OverridePropertyName("arriveLocal");
        RuleFor(x => x.Body.Carrier).MaximumLength(100);
        RuleFor(x => x.Body.BookingReference).MaximumLength(100);
        RuleFor(x => x.Body.Notes).MaximumLength(2000);
    }
}

internal sealed class SaveTransportHandler(TripsDbContext db) : IRequestHandler<SaveTransportCommand, TransportResponse>
{
    public async Task<Result<TransportResponse>> Handle(SaveTransportCommand request, CancellationToken cancellationToken)
    {
        if (!await db.CanEditAsync(request.UserId, request.TripId, cancellationToken).ConfigureAwait(false))
        {
            return TripErrors.NotFound;
        }

        TransportLeg? leg;
        if (request.LegId is { } id)
        {
            leg = await db.Transport.SingleOrDefaultAsync(l => l.Id == id && l.TripId == request.TripId, cancellationToken).ConfigureAwait(false);
            if (leg is null)
            {
                return TripErrors.ItemNotFound;
            }

            if (request.Body.Version is { } read && read != leg.Version)
            {
                return TripErrors.Changed;
            }
        }
        else
        {
            if (await db.Transport.CountAsync(l => l.TripId == request.TripId, cancellationToken).ConfigureAwait(false) >= TransportLeg.MaxPerTrip)
            {
                return TripErrors.TransportFull;
            }

            leg = new TransportLeg(Ids.New()) { TripId = request.TripId, Mode = "other", FromPlace = string.Empty, ToPlace = string.Empty };
            db.Transport.Add(leg);
        }

        var body = request.Body;
        leg.Mode = body.Mode;
        leg.FromPlace = body.FromPlace.Trim();
        leg.ToPlace = body.ToPlace.Trim();

        // Wall-clock times at each end (the validator refuses times sent with an offset); seconds are dropped.
        leg.DepartLocal = Local(body.DepartLocal);
        leg.ArriveLocal = body.ArriveLocal is null ? null : Local(body.ArriveLocal.Value);
        leg.Carrier = TripRules.Clean(body.Carrier);
        leg.BookingReference = TripRules.Clean(body.BookingReference);
        leg.Notes = TripRules.Clean(body.Notes);
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            return TripErrors.Changed;
        }

        return TransportMapping.ToResponse(leg);
    }

    private static DateTime Local(DateTime value) => new(value.Year, value.Month, value.Day, value.Hour, value.Minute, 0, DateTimeKind.Unspecified);
}

internal sealed record RemoveTransportCommand(Guid UserId, Guid TripId, Guid LegId) : IRequest<Unit>;

internal sealed class RemoveTransportHandler(TripsDbContext db) : IRequestHandler<RemoveTransportCommand, Unit>
{
    public async Task<Result<Unit>> Handle(RemoveTransportCommand request, CancellationToken cancellationToken)
    {
        await db.Transport
            .Where(l => l.Id == request.LegId && l.TripId == request.TripId && db.EditableBy(request.UserId).Any(t => t.Id == l.TripId))
            .ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        return Unit.Value;
    }
}
