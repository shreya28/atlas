using Atlas.Modules.Trips.Domain;
using Atlas.Modules.Trips.Features;
using Atlas.Modules.Trips.Persistence;
using Atlas.SharedKernel.Contracts;
using Atlas.SharedKernel.Domain;
using Atlas.SharedKernel.Messaging;
using Atlas.SharedKernel.Results;
using Atlas.SharedKernel.Time;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Modules.Trips.Sharing;

// Ideas, votes and chat are open to every member, viewers included: they are how someone who may not edit still has a say.

public sealed record IdeaRequest(string Title, string Kind, string? Place, string? Notes);

public sealed record VoteRequest(int Value);

public sealed record PlanIdeaRequest(DateOnly Date);

public sealed record MessageRequest(string Text);

public sealed record IdeaResponse(Guid Id, string Title, string Kind, string? Place, string? Notes, string SuggestedBy, bool IsMine, int For, int Against, int MyVote, DateOnly? PlannedOn, DateTimeOffset CreatedAt);

public sealed record MessageResponse(Guid Id, string Author, bool IsMine, string Text, DateTimeOffset CreatedAt);

/// <summary>Messages oldest first. <see cref="HasEarlier"/>: ask again with <c>before</c> set to the first id.</summary>
public sealed record MessagePageResponse(IReadOnlyList<MessageResponse> Messages, bool HasEarlier);

/// <summary>What a member's notice needs: the trip's title, the actor's name and everyone else on the trip.</summary>
internal sealed class TripNotices(TripsDbContext db, IPeople people, INotifier notifier)
{
    public async Task ToOthersAsync(Guid tripId, Guid actorId, string kind, string tab, Func<string, string, string> text, CancellationToken ct)
    {
        var others = await db.Members.Where(m => m.TripId == tripId && m.UserId != actorId).Select(m => m.UserId).ToListAsync(ct).ConfigureAwait(false);
        if (others.Count == 0)
        {
            return;
        }

        var title = await db.Trips.Where(t => t.Id == tripId).Select(t => t.Title).SingleAsync(ct).ConfigureAwait(false);
        var names = await people.NamesAsync([actorId], ct).ConfigureAwait(false);
        await notifier.NotifyAsync(others, new(kind, text(names.Of(actorId), title), $"/trips/{tripId}?tab={tab}", actorId, $"trip:{tripId}:{tab}"), ct).ConfigureAwait(false);
    }
}

// ---- Ideas ----

internal sealed record ListIdeasQuery(Guid UserId, Guid TripId) : IRequest<IReadOnlyList<IdeaResponse>>;

internal sealed class ListIdeasHandler(TripsDbContext db, IPeople people) : IRequestHandler<ListIdeasQuery, IReadOnlyList<IdeaResponse>>
{
    public async Task<Result<IReadOnlyList<IdeaResponse>>> Handle(ListIdeasQuery request, CancellationToken cancellationToken)
    {
        if (!await db.VisibleTo(request.UserId).AnyAsync(t => t.Id == request.TripId, cancellationToken).ConfigureAwait(false))
        {
            return TripErrors.NotFound;
        }

        var rows = await db.Ideas.AsNoTracking().Where(i => i.TripId == request.TripId)
            .Select(i => new
            {
                Idea = i,
                For = i.Votes.Count(v => v.Value > 0),
                Against = i.Votes.Count(v => v.Value < 0),
                Mine = i.Votes.Where(v => v.UserId == request.UserId).Select(v => (int)v.Value).FirstOrDefault(),
            })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var names = await people.NamesAsync([.. rows.Select(r => r.Idea.SuggestedBy).Distinct()], cancellationToken).ConfigureAwait(false);

        // Still to decide first, best liked first; then the ones already on the plan.
        return rows.OrderBy(r => r.Idea.PlannedOn is not null).ThenByDescending(r => r.For - r.Against).ThenBy(r => r.Idea.CreatedAt)
            .Select(r => new IdeaResponse(r.Idea.Id, r.Idea.Title, r.Idea.Kind, r.Idea.Place, r.Idea.Notes, names.Of(r.Idea.SuggestedBy), r.Idea.SuggestedBy == request.UserId, r.For, r.Against, r.Mine, r.Idea.PlannedOn, r.Idea.CreatedAt))
            .ToList();
    }
}

internal sealed record SuggestIdeaCommand(Guid UserId, Guid TripId, IdeaRequest Body) : IRequest<CreatedResponse>;

internal sealed class SuggestIdeaValidator : AbstractValidator<SuggestIdeaCommand>
{
    public SuggestIdeaValidator()
    {
        RuleFor(x => x.Body.Title).NotEmpty().WithMessage("Say what you’d like to do.").MaximumLength(Activity.MaxTitle).OverridePropertyName("title");
        RuleFor(x => x.Body.Kind).Must(k => ActivityKinds.All.Contains(k)).WithMessage("Choose a kind from the list.").OverridePropertyName("kind");
        RuleFor(x => x.Body.Place).MaximumLength(200).OverridePropertyName("place");
        RuleFor(x => x.Body.Notes).MaximumLength(1000).OverridePropertyName("notes");
    }
}

internal sealed class SuggestIdeaHandler(TripsDbContext db, TripNotices notices, IClock clock) : IRequestHandler<SuggestIdeaCommand, CreatedResponse>
{
    public async Task<Result<CreatedResponse>> Handle(SuggestIdeaCommand request, CancellationToken cancellationToken)
    {
        if (!await db.VisibleTo(request.UserId).AnyAsync(t => t.Id == request.TripId, cancellationToken).ConfigureAwait(false))
        {
            return TripErrors.NotFound;
        }

        if (await db.Ideas.CountAsync(i => i.TripId == request.TripId, cancellationToken).ConfigureAwait(false) >= TripIdea.MaxPerTrip)
        {
            return SharingErrors.IdeasFull;
        }

        var idea = new TripIdea(Ids.New())
        {
            TripId = request.TripId,
            SuggestedBy = request.UserId,
            Title = request.Body.Title.Trim(),
            Kind = request.Body.Kind,
            Place = TripRules.Clean(request.Body.Place),
            Notes = TripRules.Clean(request.Body.Notes),
            CreatedAt = clock.UtcNow,
        };

        // Suggesting something is voting for it.
        idea.Votes.Add(new IdeaVote { IdeaId = idea.Id, UserId = request.UserId, Value = 1 });
        db.Ideas.Add(idea);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await notices.ToOthersAsync(request.TripId, request.UserId, "trip.idea", "ideas", (name, trip) => $"{name} suggested “{idea.Title}” for “{trip}”.", cancellationToken).ConfigureAwait(false);
        return new CreatedResponse(idea.Id);
    }
}

internal sealed record VoteCommand(Guid UserId, Guid TripId, Guid IdeaId, int Value) : IRequest<Unit>;

internal sealed class VoteValidator : AbstractValidator<VoteCommand>
{
    public VoteValidator() => RuleFor(x => x.Value).InclusiveBetween(-1, 1).WithMessage("Use 1, 0 or -1.").OverridePropertyName("value");
}

internal sealed class VoteHandler(TripsDbContext db) : IRequestHandler<VoteCommand, Unit>
{
    public async Task<Result<Unit>> Handle(VoteCommand request, CancellationToken cancellationToken)
    {
        var idea = await db.Ideas.AsNoTracking()
            .Where(i => i.Id == request.IdeaId && i.TripId == request.TripId && db.VisibleTo(request.UserId).Any(t => t.Id == i.TripId))
            .Select(i => new { i.Id, i.PlannedOn }).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (idea is null)
        {
            return TripErrors.ItemNotFound;
        }

        if (idea.PlannedOn is not null)
        {
            return SharingErrors.IdeaPlanned;
        }

        if (request.Value == 0)
        {
            await db.Votes.Where(v => v.IdeaId == idea.Id && v.UserId == request.UserId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
            return Unit.Value;
        }

        var userId = request.UserId;
        var value = (short)request.Value;
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO trips.idea_votes (idea_id, user_id, value)
            SELECT id, {userId}, {value} FROM trips.trip_ideas WHERE id = {idea.Id}
            ON CONFLICT (idea_id, user_id) DO UPDATE SET value = excluded.value
            """, cancellationToken).ConfigureAwait(false);
        return Unit.Value;
    }
}

/// <summary>Puts an idea at the end of a day. The idea stays, marked with the day.</summary>
internal sealed record PlanIdeaCommand(Guid UserId, Guid TripId, Guid IdeaId, DateOnly Date) : IRequest<ActivityResponse>;

internal sealed class PlanIdeaHandler(TripsDbContext db) : IRequestHandler<PlanIdeaCommand, ActivityResponse>
{
    public async Task<Result<ActivityResponse>> Handle(PlanIdeaCommand request, CancellationToken cancellationToken)
    {
        var day = await DayLookup.EditableDayAsync(db, request.UserId, request.TripId, request.Date, cancellationToken).ConfigureAwait(false);
        if (day.Error is not null)
        {
            return day.Error;
        }

        var idea = await db.Ideas.SingleOrDefaultAsync(i => i.Id == request.IdeaId && i.TripId == request.TripId, cancellationToken).ConfigureAwait(false);
        if (idea is null)
        {
            return TripErrors.ItemNotFound;
        }

        if (idea.PlannedOn is not null)
        {
            return SharingErrors.IdeaPlanned;
        }

        var count = await db.Activities.CountAsync(a => a.DayId == day.Id, cancellationToken).ConfigureAwait(false);
        if (count >= Activity.MaxPerDay)
        {
            return TripErrors.DayFull;
        }

        var activity = new Activity(Ids.New()) { TripId = request.TripId, DayId = day.Id, Title = idea.Title, Kind = idea.Kind, Place = idea.Place, Notes = idea.Notes, Position = count };
        db.Activities.Add(activity);
        idea.PlannedOn = request.Date;
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            return SharingErrors.IdeaPlanned; // Two editors at the same moment: one activity, not two.
        }

        return GetTripHandler.ToResponse(activity);
    }
}

/// <summary>By the person who suggested it, or the owner.</summary>
internal sealed record RemoveIdeaCommand(Guid UserId, Guid TripId, Guid IdeaId) : IRequest<Unit>;

internal sealed class RemoveIdeaHandler(TripsDbContext db) : IRequestHandler<RemoveIdeaCommand, Unit>
{
    public async Task<Result<Unit>> Handle(RemoveIdeaCommand request, CancellationToken cancellationToken)
    {
        await db.Ideas
            .Where(i => i.Id == request.IdeaId && i.TripId == request.TripId
                && db.Members.Any(m => m.TripId == i.TripId && m.UserId == request.UserId && (m.Role == TripRole.Owner || i.SuggestedBy == request.UserId)))
            .ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        return Unit.Value;
    }
}

// ---- Chat ----

internal sealed record ListMessagesQuery(Guid UserId, Guid TripId, Guid? Before) : IRequest<MessagePageResponse>;

internal sealed class ListMessagesHandler(TripsDbContext db, IPeople people) : IRequestHandler<ListMessagesQuery, MessagePageResponse>
{
    public const int PageSize = 50;

    public async Task<Result<MessagePageResponse>> Handle(ListMessagesQuery request, CancellationToken cancellationToken)
    {
        if (!await db.VisibleTo(request.UserId).AnyAsync(t => t.Id == request.TripId, cancellationToken).ConfigureAwait(false))
        {
            return TripErrors.NotFound;
        }

        var messages = db.Messages.AsNoTracking().Where(m => m.TripId == request.TripId);
        if (request.Before is { } before)
        {
            // Ids are time-ordered (UUIDv7) and break ties between messages of the same instant.
            var at = await messages.Where(m => m.Id == before).Select(m => (DateTimeOffset?)m.CreatedAt).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
            if (at is null)
            {
                return TripErrors.ItemNotFound;
            }

            messages = messages.Where(m => m.CreatedAt < at || (m.CreatedAt == at && m.Id.CompareTo(before) < 0));
        }

        var rows = await messages.OrderByDescending(m => m.CreatedAt).ThenByDescending(m => m.Id).Take(PageSize + 1).ToListAsync(cancellationToken).ConfigureAwait(false);
        var page = rows.Take(PageSize).Reverse().ToList();
        var names = await people.NamesAsync([.. page.Select(m => m.AuthorId).Distinct()], cancellationToken).ConfigureAwait(false);
        return new MessagePageResponse([.. page.Select(m => new MessageResponse(m.Id, names.Of(m.AuthorId), m.AuthorId == request.UserId, m.Text, m.CreatedAt))], rows.Count > PageSize);
    }
}

internal sealed record PostMessageCommand(Guid UserId, Guid TripId, string Text) : IRequest<CreatedResponse>;

internal sealed class PostMessageValidator : AbstractValidator<PostMessageCommand>
{
    public PostMessageValidator() => RuleFor(x => x.Text).NotEmpty().WithMessage("Write something first.").MaximumLength(TripMessage.MaxLength).OverridePropertyName("text");
}

internal sealed class PostMessageHandler(TripsDbContext db, TripNotices notices, IClock clock) : IRequestHandler<PostMessageCommand, CreatedResponse>
{
    public async Task<Result<CreatedResponse>> Handle(PostMessageCommand request, CancellationToken cancellationToken)
    {
        if (!await db.VisibleTo(request.UserId).AnyAsync(t => t.Id == request.TripId, cancellationToken).ConfigureAwait(false))
        {
            return TripErrors.NotFound;
        }

        var now = clock.UtcNow;
        var since = now.AddMinutes(-1);
        if (await db.Messages.CountAsync(m => m.TripId == request.TripId && m.AuthorId == request.UserId && m.CreatedAt > since, cancellationToken).ConfigureAwait(false) >= TripMessage.MaxPerMinute)
        {
            return SharingErrors.SlowDown;
        }

        if (await db.Messages.CountAsync(m => m.TripId == request.TripId, cancellationToken).ConfigureAwait(false) >= TripMessage.MaxPerTrip)
        {
            return SharingErrors.MessagesFull;
        }

        var message = new TripMessage(Ids.New()) { TripId = request.TripId, AuthorId = request.UserId, Text = request.Text.Trim(), CreatedAt = now };
        db.Messages.Add(message);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        // The message itself is not copied into the notification.
        await notices.ToOthersAsync(request.TripId, request.UserId, "trip.message", "chat", (name, trip) => $"{name} wrote in “{trip}”.", cancellationToken).ConfigureAwait(false);
        return new CreatedResponse(message.Id);
    }
}

/// <summary>By its author, or the owner.</summary>
internal sealed record RemoveMessageCommand(Guid UserId, Guid TripId, Guid MessageId) : IRequest<Unit>;

internal sealed class RemoveMessageHandler(TripsDbContext db) : IRequestHandler<RemoveMessageCommand, Unit>
{
    public async Task<Result<Unit>> Handle(RemoveMessageCommand request, CancellationToken cancellationToken)
    {
        await db.Messages
            .Where(x => x.Id == request.MessageId && x.TripId == request.TripId
                && db.Members.Any(m => m.TripId == x.TripId && m.UserId == request.UserId && (m.Role == TripRole.Owner || x.AuthorId == request.UserId)))
            .ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        return Unit.Value;
    }
}
