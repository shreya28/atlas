using Atlas.Modules.Memories.Domain;
using Atlas.Modules.Memories.Persistence;
using Atlas.SharedKernel.Contracts;
using Atlas.SharedKernel.Results;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Modules.Memories.Features;

internal static class MemoryErrors
{
    public static readonly Error NotFound = Error.NotFound("memories.not_found", "That isn’t here any more, or it isn’t shared with you.");
    public static readonly Error Changed = Error.Conflict("memories.changed", "This was changed somewhere else. Look at the latest version, then try again.");
    public static readonly Error StorageFull = Error.Conflict("memories.storage_full", "Your photo storage is full. Delete something to make room.");
    public static readonly Error TooMany = Error.Conflict("memories.too_many", "You have reached the limit here. Delete something first.");

    public static Error Invalid(string field, string message) => Error.Validation(new Dictionary<string, string[]> { [field] = [message] });
}

/// <summary>
/// The one place that decides who sees what. A memory is its owner's alone. Something shared with a trip is seen by the
/// people on that trip now, and only while its owner is on it too, so leaving a trip ends the sharing both ways.
/// </summary>
internal sealed class MemoryAccess(MemoriesDbContext db, ITripDirectory trips)
{
    private IReadOnlyDictionary<Guid, TripFacts>? mine;
    private Guid loadedFor;

    public async Task<IReadOnlyDictionary<Guid, TripFacts>> TripsAsync(Guid userId, CancellationToken ct)
    {
        if (mine is null || loadedFor != userId)
        {
            mine = (await trips.ListAsync(userId, ct).ConfigureAwait(false)).ToDictionary(t => t.Id);
            loadedFor = userId;
        }

        return mine;
    }

    public async Task<bool> SeesAsync(Guid userId, Guid ownerId, Visibility visibility, Guid? tripId, CancellationToken ct) =>
        ownerId == userId
        || (visibility == Visibility.Trip && tripId is { } trip
            && (await TripsAsync(userId, ct).ConfigureAwait(false)).TryGetValue(trip, out var facts) && facts.Members.Contains(ownerId));

    public async Task<bool> SeesAsync(Guid userId, MediaItem media, CancellationToken ct)
    {
        if (media.OwnerId == userId)
        {
            return true;
        }

        var shared = await db.Entries.Where(e => e.Id == media.EntryId)
            .Join(db.Journals.Where(j => j.Visibility == Visibility.Trip), e => e.JournalId, j => j.Id, (_, j) => j.TripId)
            .Union(db.AlbumItems.Where(i => i.MediaId == media.Id).Join(db.Albums.Where(a => a.Visibility == Visibility.Trip), i => i.AlbumId, a => a.Id, (_, a) => a.TripId))
            .ToListAsync(ct).ConfigureAwait(false);
        foreach (var trip in shared)
        {
            if (await SeesAsync(userId, media.OwnerId, Visibility.Trip, trip, ct).ConfigureAwait(false))
            {
                return true;
            }
        }

        return false;
    }

    public async Task<TripTag?> TagAsync(Guid userId, Guid? tripId, CancellationToken ct) =>
        tripId is { } id && (await TripsAsync(userId, ct).ConfigureAwait(false)).TryGetValue(id, out var trip) ? new(trip.Id, trip.Title) : null;

    /// <summary>Checks the trip chosen for something: one you are on, and always given when sharing.</summary>
    public async Task<Error?> CheckTripAsync(Guid userId, Guid? tripId, Visibility visibility, CancellationToken ct)
    {
        if (tripId is not { } id)
        {
            return visibility == Visibility.Trip ? MemoryErrors.Invalid("tripId", "Choose the trip to share this with.") : null;
        }

        return (await TripsAsync(userId, ct).ConfigureAwait(false)).ContainsKey(id) ? null : MemoryErrors.Invalid("tripId", "Choose one of your trips.");
    }

    public static MediaResponse ToResponse(MediaItem m, Guid viewer)
    {
        var own = m.OwnerId == viewer;
        return new(m.Id, m.Kind.ToString().ToLowerInvariant(), m.Width, m.Height, m.DurationSeconds, m.TakenOn, m.Caption, m.PlaceName, own, m.EntryId,
            own ? m.TripId : null, own ? m.Latitude : null, own ? m.Longitude : null, own ? m.SizeBytes : null);
    }
}

/// <summary>Tells the others on a trip that something was shared with them. Names the person and the trip, never the title.</summary>
internal sealed class ShareNotices(IPeople people, INotifier notifier, MemoryAccess access)
{
    public async Task SendAsync(Guid userId, Guid tripId, string what, string link, CancellationToken ct)
    {
        if (!(await access.TripsAsync(userId, ct).ConfigureAwait(false)).TryGetValue(tripId, out var trip) || trip.Members.Count < 2)
        {
            return;
        }

        var name = (await people.NamesAsync([userId], ct).ConfigureAwait(false)).GetValueOrDefault(userId) ?? "Someone";
        await notifier.NotifyAsync([.. trip.Members.Where(m => m != userId)], new("memories.shared", $"{name} shared {what} from “{trip.Title}”.", link, userId, $"trip:{tripId}:memories:{userId}"), ct).ConfigureAwait(false);
    }
}
