namespace Atlas.SharedKernel.Contracts;

/// <summary>
/// Tells the open browser tabs of the given people that something changed. Messages say what changed, never its
/// content: the tab fetches it again through the API, which checks access every time.
/// </summary>
public interface ILiveUpdates
{
    /// <summary>Never throws: a page that misses an update shows it on its next load.</summary>
    Task SendAsync(IReadOnlyCollection<Guid> userIds, string name, object payload);
}

/// <summary>Who may see a trip right now (implemented by Trips). Used to decide who may watch it and who hears about it.</summary>
public interface ITripAudience
{
    Task<IReadOnlyList<Guid>> MembersAsync(Guid tripId, CancellationToken cancellationToken);
}
