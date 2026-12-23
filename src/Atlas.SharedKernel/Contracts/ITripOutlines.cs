namespace Atlas.SharedKernel.Contracts;

/// <summary>
/// What of a trip may be offered for sharing: the order of things and nothing else. No dates, times, costs, notes, booking
/// references, stays, tickets, documents or people. The owner still looks it over and edits it before anything is posted.
/// </summary>
public sealed record TripOutline(string Title, string? PlaceSlug, IReadOnlyList<TripOutlineDay> Days);

public sealed record TripOutlineDay(string? Title, IReadOnlyList<TripOutlineItem> Items);

public sealed record TripOutlineItem(string Title, string Kind, string? Place);

/// <summary>Reads a trip as an outline (implemented by Trips). Only for its owner: publishing the plan is not up to the others on it.</summary>
public interface ITripOutlines
{
    Task<TripOutline?> ReadAsync(Guid tripId, Guid ownerId, CancellationToken cancellationToken);
}
