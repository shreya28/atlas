namespace Atlas.Infrastructure.Live;

/// <summary>
/// Which open tabs are looking at which trip. Kept in memory only and never stored. With more than one API instance
/// each would know only its own tabs, so scaling out (M13) needs a shared backplane.
/// </summary>
public sealed class LivePresence
{
    /// <summary>Open tabs per person. More than this is a script, not a traveller.</summary>
    public const int MaxConnectionsPerUser = 20;

    private readonly Lock _gate = new();
    private readonly Dictionary<string, Connection> _connections = [];

    private sealed record Connection(Guid UserId, Guid? TripId);

    /// <summary>False when the person already has too many open connections.</summary>
    public bool Add(string connectionId, Guid userId)
    {
        lock (_gate)
        {
            if (_connections.Values.Count(c => c.UserId == userId) >= MaxConnectionsPerUser)
            {
                return false;
            }

            _connections[connectionId] = new(userId, null);
            return true;
        }
    }

    /// <summary>Sets what a tab is looking at and returns what it looked at before.</summary>
    public Guid? Watch(string connectionId, Guid? tripId)
    {
        lock (_gate)
        {
            if (!_connections.TryGetValue(connectionId, out var connection))
            {
                return null;
            }

            _connections[connectionId] = connection with { TripId = tripId };
            return connection.TripId;
        }
    }

    public Guid? Remove(string connectionId)
    {
        lock (_gate)
        {
            return _connections.Remove(connectionId, out var connection) ? connection.TripId : null;
        }
    }

    public IReadOnlyList<(string ConnectionId, Guid UserId)> Watching(Guid tripId)
    {
        lock (_gate)
        {
            return [.. _connections.Where(c => c.Value.TripId == tripId).Select(c => (c.Key, c.Value.UserId))];
        }
    }
}
