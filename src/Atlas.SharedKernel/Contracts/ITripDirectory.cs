namespace Atlas.SharedKernel.Contracts;

/// <summary>What another module may know about a trip a person is on.</summary>
public sealed record TripFacts(Guid Id, string Title, string Currency, DateOnly StartDate, DateOnly EndDate, bool IsOwner, bool CanEdit, IReadOnlyList<Guid> Members);

/// <summary>Trips as one person may see them (implemented by Trips). A trip they are not on is simply not there.</summary>
public interface ITripDirectory
{
    Task<TripFacts?> FindAsync(Guid tripId, Guid userId, CancellationToken cancellationToken);

    Task<IReadOnlyList<TripFacts>> ListAsync(Guid userId, CancellationToken cancellationToken);
}

/// <summary>A module that keeps data about trips registers one of these, so that a deleted trip takes that data with it.</summary>
public interface ITripDataOwner
{
    /// <summary>Called before the trips go, so that a failure leaves them there to delete again. Must be idempotent.</summary>
    Task DeleteForTripsAsync(IReadOnlyCollection<Guid> tripIds, CancellationToken cancellationToken);
}
