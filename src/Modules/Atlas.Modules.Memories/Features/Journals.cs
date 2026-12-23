using Atlas.AI.Contracts;
using Atlas.Modules.Memories.Domain;
using Atlas.Modules.Memories.Persistence;
using Atlas.SharedKernel.Contracts;
using Atlas.SharedKernel.Domain;
using Atlas.SharedKernel.Messaging;
using Atlas.SharedKernel.Results;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Modules.Memories.Features;

internal sealed record ListJournalsQuery(Guid UserId) : IRequest<IReadOnlyList<JournalSummary>>;

internal sealed class ListJournalsHandler(MemoriesDbContext db, MemoryAccess access, IPeople people) : IRequestHandler<ListJournalsQuery, IReadOnlyList<JournalSummary>>
{
    public async Task<Result<IReadOnlyList<JournalSummary>>> Handle(ListJournalsQuery request, CancellationToken cancellationToken)
    {
        var trips = await access.TripsAsync(request.UserId, cancellationToken).ConfigureAwait(false);
        var ids = trips.Keys.ToList();
        var found = await db.Journals.AsNoTracking()
            .Where(j => j.OwnerId == request.UserId || (j.Visibility == Visibility.Trip && j.TripId != null && ids.Contains(j.TripId.Value)))
            .Select(j => new
            {
                Journal = j,
                Entries = db.Entries.Count(e => e.JournalId == j.Id),
                From = db.Entries.Where(e => e.JournalId == j.Id).Min(e => (DateOnly?)e.HappenedOn),
                To = db.Entries.Where(e => e.JournalId == j.Id).Max(e => (DateOnly?)e.HappenedOn),
                Cover = db.Media.Where(m => m.Kind == MediaKind.Photo && db.Entries.Any(e => e.Id == m.EntryId && e.JournalId == j.Id)).OrderBy(m => m.TakenOn).ThenBy(m => m.Id).Select(m => (Guid?)m.Id).FirstOrDefault(),
            })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var visible = found.Where(f => f.Journal.OwnerId == request.UserId || trips[f.Journal.TripId!.Value].Members.Contains(f.Journal.OwnerId)).ToList();
        var names = await people.NamesAsync([.. visible.Select(f => f.Journal.OwnerId).Distinct()], cancellationToken).ConfigureAwait(false);
        return visible.OrderByDescending(f => f.To ?? DateOnly.FromDateTime(f.Journal.CreatedAt.UtcDateTime)).ThenBy(f => f.Journal.Title)
            .Select(f => new JournalSummary(
                f.Journal.Id, f.Journal.Title, f.Journal.TripId is { } t && trips.TryGetValue(t, out var trip) ? new(trip.Id, trip.Title) : null,
                f.Journal.Visibility.ToString().ToLowerInvariant(), f.Journal.OwnerId == request.UserId, names.GetValueOrDefault(f.Journal.OwnerId) ?? "Someone",
                f.Entries, f.From, f.To, f.Cover))
            .ToList();
    }
}

internal sealed record GetJournalQuery(Guid UserId, Guid JournalId) : IRequest<JournalResponse>;

internal sealed class GetJournalHandler(MemoriesDbContext db, MemoryAccess access, IPeople people) : IRequestHandler<GetJournalQuery, JournalResponse>
{
    public async Task<Result<JournalResponse>> Handle(GetJournalQuery request, CancellationToken cancellationToken)
    {
        var journal = await db.Journals.AsNoTracking().SingleOrDefaultAsync(j => j.Id == request.JournalId, cancellationToken).ConfigureAwait(false);
        if (journal is null || !await access.SeesAsync(request.UserId, journal.OwnerId, journal.Visibility, journal.TripId, cancellationToken).ConfigureAwait(false))
        {
            return MemoryErrors.NotFound;
        }

        var entries = await db.Entries.AsNoTracking().Where(e => e.JournalId == journal.Id).OrderBy(e => e.HappenedOn).ThenBy(e => e.Id).ToListAsync(cancellationToken).ConfigureAwait(false);
        var media = (await db.Media.AsNoTracking().Where(m => db.Entries.Any(e => e.Id == m.EntryId && e.JournalId == journal.Id)).OrderBy(m => m.TakenOn).ThenBy(m => m.Id)
            .ToListAsync(cancellationToken).ConfigureAwait(false)).ToLookup(m => m.EntryId);
        var names = await people.NamesAsync([journal.OwnerId], cancellationToken).ConfigureAwait(false);
        return new JournalResponse(
            journal.Id, journal.Title, await access.TagAsync(request.UserId, journal.TripId, cancellationToken).ConfigureAwait(false), journal.Visibility.ToString().ToLowerInvariant(),
            journal.OwnerId == request.UserId, names.GetValueOrDefault(journal.OwnerId) ?? "Someone", journal.Version,
            [.. entries.Select(e => new EntryResponse(e.Id, e.Title, e.Body, e.HappenedOn, e.PlaceName, [.. media[e.Id].Select(m => MemoryAccess.ToResponse(m, request.UserId))], e.Version))]);
    }
}

/// <summary>Starts a journal, or edits one when <paramref name="JournalId"/> is given.</summary>
internal sealed record SaveJournalCommand(Guid UserId, Guid? JournalId, SaveJournalRequest Body) : IRequest<SavedResponse>;

internal sealed class SaveJournalValidator : AbstractValidator<SaveJournalCommand>
{
    public SaveJournalValidator()
    {
        RuleFor(x => x.Body.Title).Must(t => !string.IsNullOrWhiteSpace(t)).WithMessage("Give it a title.")
            .MaximumLength(Journal.MaxTitle).WithMessage($"Use up to {Journal.MaxTitle} characters.");
        RuleFor(x => x.Body.Visibility).IsEnumName(typeof(Visibility), caseSensitive: false).WithMessage("Choose who can see it.");
        RuleFor(x => x.Body.Version).NotNull().When(x => x.JournalId is not null).WithMessage("Send the version you read.");
    }
}

internal sealed class SaveJournalHandler(MemoriesDbContext db, MemoryAccess access, ShareNotices notices, ISearchIndex index) : IRequestHandler<SaveJournalCommand, SavedResponse>
{
    public async Task<Result<SavedResponse>> Handle(SaveJournalCommand request, CancellationToken cancellationToken)
    {
        var visibility = Enum.Parse<Visibility>(request.Body.Visibility, ignoreCase: true);
        if (await access.CheckTripAsync(request.UserId, request.Body.TripId, visibility, cancellationToken).ConfigureAwait(false) is { } wrong)
        {
            return wrong;
        }

        Journal? journal;
        if (request.JournalId is { } id)
        {
            journal = await db.Journals.SingleOrDefaultAsync(j => j.Id == id && j.OwnerId == request.UserId, cancellationToken).ConfigureAwait(false);
            if (journal is null)
            {
                return MemoryErrors.NotFound;
            }

            if (journal.Version != request.Body.Version)
            {
                return MemoryErrors.Changed;
            }
        }
        else
        {
            if (await db.Journals.CountAsync(j => j.OwnerId == request.UserId, cancellationToken).ConfigureAwait(false) >= Journal.MaxPerPerson)
            {
                return MemoryErrors.TooMany;
            }

            journal = new(Ids.New()) { OwnerId = request.UserId, Title = "" };
            db.Journals.Add(journal);
        }

        var newlyShared = visibility == Visibility.Trip && (journal.Visibility != Visibility.Trip || journal.TripId != request.Body.TripId);
        journal.Title = request.Body.Title.Trim();
        journal.TripId = request.Body.TripId;
        journal.Visibility = visibility;
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            return MemoryErrors.Changed;
        }

        if (request.JournalId is not null)
        {
            index.Changed(EntrySearchSource.SourceName, await db.Entries.Where(e => e.JournalId == journal.Id).Select(e => e.Id).ToListAsync(cancellationToken).ConfigureAwait(false));
        }

        if (newlyShared)
        {
            await notices.SendAsync(request.UserId, journal.TripId!.Value, "a journal", $"/journal/{journal.Id}", cancellationToken).ConfigureAwait(false);
        }

        return new SavedResponse(journal.Id);
    }
}

/// <summary>Deletes the journal and what was written in it. Its photos stay under Travel memories.</summary>
internal sealed record DeleteJournalCommand(Guid UserId, Guid JournalId) : IRequest<Unit>;

internal sealed class DeleteJournalHandler(MemoriesDbContext db, ISearchIndex index) : IRequestHandler<DeleteJournalCommand, Unit>
{
    public async Task<Result<Unit>> Handle(DeleteJournalCommand request, CancellationToken cancellationToken)
    {
        var entries = await db.Entries.Where(e => e.JournalId == request.JournalId).Select(e => e.Id).ToListAsync(cancellationToken).ConfigureAwait(false);
        if (await db.Journals.Where(j => j.Id == request.JournalId && j.OwnerId == request.UserId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false) > 0)
        {
            await index.RemoveAsync(EntrySearchSource.SourceName, entries, CancellationToken.None).ConfigureAwait(false);
        }

        return Unit.Value; // Someone else's, or already gone: nothing happens, and nothing is said about it.
    }
}

internal sealed record SaveEntryCommand(Guid UserId, Guid JournalId, Guid? EntryId, SaveEntryRequest Body) : IRequest<SavedResponse>;

internal sealed class SaveEntryValidator : AbstractValidator<SaveEntryCommand>
{
    public SaveEntryValidator()
    {
        RuleFor(x => x.Body.Title).MaximumLength(JournalEntry.MaxTitle).WithMessage($"Use up to {JournalEntry.MaxTitle} characters.");
        RuleFor(x => x.Body.Body).MaximumLength(JournalEntry.MaxBody).WithMessage($"Use up to {JournalEntry.MaxBody} characters.");
        RuleFor(x => x.Body).Must(b => !string.IsNullOrWhiteSpace(b.Body) || b.MediaIds is { Count: > 0 }).WithMessage("Write something, or add a photo.").OverridePropertyName("body");
        RuleFor(x => x.Body.Place).MaximumLength(MediaItem.MaxPlace).WithMessage($"Use up to {MediaItem.MaxPlace} characters.");
        RuleFor(x => x.Body.Date).Must(MediaRules.IsPossible).WithMessage(MediaRules.DateProblem);
        RuleFor(x => x.Body.MediaIds).Must(m => m is null || m.Count <= JournalEntry.MaxMedia).WithMessage($"Add up to {JournalEntry.MaxMedia} photos and videos to one entry.");
        RuleFor(x => x.Body.Version).NotNull().When(x => x.EntryId is not null).WithMessage("Send the version you read.");
    }
}

internal sealed class SaveEntryHandler(MemoriesDbContext db, ISearchIndex index) : IRequestHandler<SaveEntryCommand, SavedResponse>
{
    public async Task<Result<SavedResponse>> Handle(SaveEntryCommand request, CancellationToken cancellationToken)
    {
        var journal = await db.Journals.AsNoTracking().SingleOrDefaultAsync(j => j.Id == request.JournalId && j.OwnerId == request.UserId, cancellationToken).ConfigureAwait(false);
        if (journal is null)
        {
            return MemoryErrors.NotFound;
        }

        var body = request.Body;
        JournalEntry? entry;
        if (request.EntryId is { } id)
        {
            entry = await db.Entries.SingleOrDefaultAsync(e => e.Id == id && e.JournalId == journal.Id, cancellationToken).ConfigureAwait(false);
            if (entry is null)
            {
                return MemoryErrors.NotFound;
            }

            if (entry.Version != body.Version)
            {
                return MemoryErrors.Changed;
            }
        }
        else
        {
            if (await db.Entries.CountAsync(e => e.JournalId == journal.Id, cancellationToken).ConfigureAwait(false) >= JournalEntry.MaxPerJournal)
            {
                return MemoryErrors.TooMany;
            }

            entry = new(Ids.New()) { JournalId = journal.Id, Body = "" };
            db.Entries.Add(entry);
        }

        var wanted = (body.MediaIds ?? []).Distinct().ToList();
        var media = await db.Media.Where(m => m.OwnerId == request.UserId && (wanted.Contains(m.Id) || m.EntryId == entry.Id)).ToListAsync(cancellationToken).ConfigureAwait(false);
        if (media.Count(m => wanted.Contains(m.Id)) != wanted.Count)
        {
            return MemoryErrors.Invalid("mediaIds", "One of the photos isn’t there any more.");
        }

        if (media.Any(m => wanted.Contains(m.Id) && m.EntryId is not null && m.EntryId != entry.Id))
        {
            // Moving it silently could show a private photo to a trip, or empty another entry.
            return MemoryErrors.Invalid("mediaIds", "One of the photos is already in another entry.");
        }

        entry.Title = MediaRules.Clean(body.Title);
        entry.Body = (body.Body ?? "").Trim();
        entry.HappenedOn = body.Date;
        entry.PlaceName = MediaRules.Clean(body.Place);
        entry.UpdatedAt = DateTimeOffset.UtcNow; // Always writes the row, so that changing only the photos is a new version too.
        foreach (var item in media)
        {
            item.EntryId = wanted.Contains(item.Id) ? entry.Id : null;
            item.TripId ??= item.EntryId is null ? null : journal.TripId;
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            return MemoryErrors.Changed;
        }

        index.Changed(EntrySearchSource.SourceName, [entry.Id]);
        return new SavedResponse(entry.Id);
    }
}

internal sealed record DeleteEntryCommand(Guid UserId, Guid JournalId, Guid EntryId) : IRequest<Unit>;

internal sealed class DeleteEntryHandler(MemoriesDbContext db, ISearchIndex index) : IRequestHandler<DeleteEntryCommand, Unit>
{
    public async Task<Result<Unit>> Handle(DeleteEntryCommand request, CancellationToken cancellationToken)
    {
        var deleted = await db.Entries.Where(e => e.Id == request.EntryId && e.JournalId == request.JournalId && db.Journals.Any(j => j.Id == e.JournalId && j.OwnerId == request.UserId))
            .ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        if (deleted > 0)
        {
            await index.RemoveAsync(EntrySearchSource.SourceName, [request.EntryId], CancellationToken.None).ConfigureAwait(false);
        }

        return Unit.Value;
    }
}
