using Atlas.Modules.Trips.Domain;
using Atlas.Modules.Trips.Persistence;
using Atlas.SharedKernel.Domain;
using Atlas.SharedKernel.Messaging;
using Atlas.SharedKernel.Results;
using Atlas.SharedKernel.Time;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Modules.Trips.Features;

// ---- Packing ----

internal sealed record ListPackingQuery(Guid UserId, Guid TripId) : IRequest<IReadOnlyList<PackingItemResponse>>;

internal sealed class ListPackingHandler(TripsDbContext db) : IRequestHandler<ListPackingQuery, IReadOnlyList<PackingItemResponse>>
{
    public async Task<Result<IReadOnlyList<PackingItemResponse>>> Handle(ListPackingQuery request, CancellationToken cancellationToken)
    {
        if (!await db.VisibleTo(request.UserId).AnyAsync(t => t.Id == request.TripId, cancellationToken).ConfigureAwait(false))
        {
            return TripErrors.NotFound;
        }

        return await db.Packing.AsNoTracking().Where(p => p.TripId == request.TripId)
            .OrderBy(p => p.Category).ThenBy(p => p.Position)
            .Select(p => new PackingItemResponse(p.Id, p.Text, p.Category, p.IsPacked))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
    }
}

internal sealed record SavePackingCommand(Guid UserId, Guid TripId, Guid? ItemId, PackingRequest Body) : IRequest<PackingItemResponse>;

internal sealed class SavePackingValidator : AbstractValidator<SavePackingCommand>
{
    public SavePackingValidator()
    {
        RuleFor(x => x.Body.Text).NotEmpty().WithMessage("Say what to pack.").MaximumLength(120);
        RuleFor(x => x.Body.Category).MaximumLength(40);
    }
}

internal sealed class SavePackingHandler(TripsDbContext db) : IRequestHandler<SavePackingCommand, PackingItemResponse>
{
    public const string DefaultCategory = "General";

    public async Task<Result<PackingItemResponse>> Handle(SavePackingCommand request, CancellationToken cancellationToken)
    {
        if (!await db.CanEditAsync(request.UserId, request.TripId, cancellationToken).ConfigureAwait(false))
        {
            return TripErrors.NotFound;
        }

        PackingItem? item;
        if (request.ItemId is { } id)
        {
            item = await db.Packing.SingleOrDefaultAsync(p => p.Id == id && p.TripId == request.TripId, cancellationToken).ConfigureAwait(false);
            if (item is null)
            {
                return TripErrors.ItemNotFound;
            }
        }
        else
        {
            var count = await db.Packing.CountAsync(p => p.TripId == request.TripId, cancellationToken).ConfigureAwait(false);
            if (count >= PackingItem.MaxPerTrip)
            {
                return TripErrors.PackingFull;
            }

            item = new PackingItem(Ids.New()) { TripId = request.TripId, Text = string.Empty, Category = DefaultCategory, Position = count };
            db.Packing.Add(item);
        }

        item.Text = request.Body.Text.Trim();
        item.Category = TripRules.Clean(request.Body.Category) ?? DefaultCategory;
        item.IsPacked = request.Body.IsPacked ?? item.IsPacked;
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new PackingItemResponse(item.Id, item.Text, item.Category, item.IsPacked);
    }
}

internal sealed record RemovePackingCommand(Guid UserId, Guid TripId, Guid ItemId) : IRequest<Unit>;

internal sealed class RemovePackingHandler(TripsDbContext db) : IRequestHandler<RemovePackingCommand, Unit>
{
    public async Task<Result<Unit>> Handle(RemovePackingCommand request, CancellationToken cancellationToken)
    {
        await db.Packing
            .Where(p => p.Id == request.ItemId && p.TripId == request.TripId && db.EditableBy(request.UserId).Any(t => t.Id == p.TripId))
            .ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        return Unit.Value;
    }
}

/// <summary>Ticks every item off again, for the trip home.</summary>
internal sealed record UnpackAllCommand(Guid UserId, Guid TripId) : IRequest<Unit>;

internal sealed class UnpackAllHandler(TripsDbContext db) : IRequestHandler<UnpackAllCommand, Unit>
{
    public async Task<Result<Unit>> Handle(UnpackAllCommand request, CancellationToken cancellationToken)
    {
        if (!await db.CanEditAsync(request.UserId, request.TripId, cancellationToken).ConfigureAwait(false))
        {
            return TripErrors.NotFound;
        }

        await db.Packing.Where(p => p.TripId == request.TripId && p.IsPacked)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.IsPacked, false), cancellationToken).ConfigureAwait(false);
        return Unit.Value;
    }
}

// ---- Reminders ----

internal sealed record ListRemindersQuery(Guid UserId, Guid TripId) : IRequest<IReadOnlyList<ReminderResponse>>;

internal sealed class ListRemindersHandler(TripsDbContext db) : IRequestHandler<ListRemindersQuery, IReadOnlyList<ReminderResponse>>
{
    public async Task<Result<IReadOnlyList<ReminderResponse>>> Handle(ListRemindersQuery request, CancellationToken cancellationToken)
    {
        if (!await db.VisibleTo(request.UserId).AnyAsync(t => t.Id == request.TripId, cancellationToken).ConfigureAwait(false))
        {
            return TripErrors.NotFound;
        }

        // Reminders are personal: each member sees only their own.
        return await db.Reminders.AsNoTracking().Where(r => r.TripId == request.TripId && r.UserId == request.UserId)
            .OrderBy(r => r.RemindAt)
            .Select(r => new ReminderResponse(r.Id, r.RemindAt, r.Text, r.SentAt))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
    }
}

internal sealed record AddReminderCommand(Guid UserId, Guid TripId, ReminderRequest Body) : IRequest<ReminderResponse>;

internal sealed class AddReminderValidator : AbstractValidator<AddReminderCommand>
{
    public AddReminderValidator(IClock clock)
    {
        RuleFor(x => x.Body.Text).NotEmpty().WithMessage("Say what to remind you about.").MaximumLength(300);
        RuleFor(x => x.Body.RemindAt).GreaterThan(_ => clock.UtcNow.AddMinutes(1)).WithMessage("Choose a time in the future.")
            .LessThan(_ => clock.UtcNow.AddYears(2)).WithMessage("Choose a time within the next two years.");
    }
}

internal sealed class AddReminderHandler(TripsDbContext db, IClock clock) : IRequestHandler<AddReminderCommand, ReminderResponse>
{
    public async Task<Result<ReminderResponse>> Handle(AddReminderCommand request, CancellationToken cancellationToken)
    {
        if (!await db.VisibleTo(request.UserId).AnyAsync(t => t.Id == request.TripId, cancellationToken).ConfigureAwait(false))
        {
            return TripErrors.NotFound;
        }

        if (await db.Reminders.CountAsync(r => r.TripId == request.TripId && r.UserId == request.UserId, cancellationToken).ConfigureAwait(false) >= Reminder.MaxPerTrip)
        {
            return TripErrors.RemindersFull;
        }

        var reminder = new Reminder(Ids.New())
        {
            TripId = request.TripId,
            UserId = request.UserId,
            RemindAt = request.Body.RemindAt.ToUniversalTime(),
            Text = request.Body.Text.Trim(),
            CreatedAt = clock.UtcNow,
        };
        db.Reminders.Add(reminder);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new ReminderResponse(reminder.Id, reminder.RemindAt, reminder.Text, null);
    }
}

internal sealed record RemoveReminderCommand(Guid UserId, Guid TripId, Guid ReminderId) : IRequest<Unit>;

internal sealed class RemoveReminderHandler(TripsDbContext db) : IRequestHandler<RemoveReminderCommand, Unit>
{
    public async Task<Result<Unit>> Handle(RemoveReminderCommand request, CancellationToken cancellationToken)
    {
        await db.Reminders.Where(r => r.Id == request.ReminderId && r.TripId == request.TripId && r.UserId == request.UserId)
            .ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        return Unit.Value;
    }
}
