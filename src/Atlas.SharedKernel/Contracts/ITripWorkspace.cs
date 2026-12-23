using Atlas.SharedKernel.Results;

namespace Atlas.SharedKernel.Contracts;

/// <summary>
/// What of a trip its assistant may read: where, when and what is planned. No notes, booking references, stays, journeys,
/// documents, expenses or people beyond how many there are.
/// </summary>
public sealed record TripSnapshot(
    string Title,
    DateOnly StartDate,
    DateOnly EndDate,
    string Currency,
    int People,
    bool CanEdit,
    IReadOnlyList<TripSnapshotStop> Stops,
    IReadOnlyList<TripSnapshotDay> Days);

public sealed record TripSnapshotStop(string? Slug, string Name, string? Country, DateOnly? ArriveOn, DateOnly? DepartOn);

public sealed record TripSnapshotDay(DateOnly Date, string? Title, IReadOnlyList<TripSnapshotItem> Items);

public sealed record TripSnapshotItem(TripItemRef Ref, TripItemPlan Plan);

/// <summary>An item as it was when it was read. If it has changed since, a change to it is refused.</summary>
public sealed record TripItemRef(Guid Id, uint Version);

public sealed record TripItemPlan(DateOnly Date, string Title, string Kind, TimeOnly? StartTime, TimeOnly? EndTime, string? Place, decimal? EstimatedCost);

/// <summary>Reads a trip for its assistant, and makes one change that the person confirmed (implemented by Trips, with all its own rules).</summary>
public interface ITripWorkspace
{
    /// <summary>Null when the person isn't on the trip, or there is no such trip.</summary>
    Task<TripSnapshot?> ReadAsync(Guid userId, Guid tripId, CancellationToken cancellationToken);

    /// <summary>No item: adds the plan. No plan: removes the item. Both: changes the item, whose notes and booking reference stay.</summary>
    Task<Result<Unit>> ChangeAsync(Guid userId, Guid tripId, TripItemRef? item, TripItemPlan? plan, CancellationToken cancellationToken);
}
