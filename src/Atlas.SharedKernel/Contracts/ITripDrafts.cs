using Atlas.SharedKernel.Results;

namespace Atlas.SharedKernel.Contracts;

/// <summary>A finished plan to turn into a trip. Days follow each other from <see cref="StartDate"/>.</summary>
public sealed record TripDraft(string Title, DateOnly StartDate, string Currency, string? PlaceSlug, string? TimeZone, IReadOnlyList<TripDraftDay> Days);

public sealed record TripDraftDay(string? Title, IReadOnlyList<TripDraftActivity> Activities);

public sealed record TripDraftActivity(string Title, string Kind, TimeOnly? StartTime, TimeOnly? EndTime, string? Place, decimal? EstimatedCost, string? Notes);

/// <summary>Lets the planner save a plan as a trip without touching the trips tables (implemented by Trips).</summary>
public interface ITripDrafts
{
    Task<Result<Guid>> CreateAsync(Guid userId, TripDraft draft, CancellationToken cancellationToken);

    /// <summary>Whether the person can still open this trip.</summary>
    Task<bool> ExistsAsync(Guid userId, Guid tripId, CancellationToken cancellationToken);
}
