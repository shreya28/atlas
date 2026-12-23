namespace Atlas.AI.Retrieval;

/// <summary>
/// What has changed since the index last looked. It is only a hint, kept in memory: whatever is lost in a restart is
/// found by the regular comparison with the sources.
/// </summary>
internal sealed class ChangeQueue : IDisposable
{
    private readonly Lock gate = new();
    private readonly SemaphoreSlim signal = new(0, 1);
    private HashSet<(string Source, Guid Id)> waiting = [];

    /// <summary>Passages the model refused. They stay findable by words, and are tried again after a restart.</summary>
    public HashSet<Guid> Refused { get; } = [];

    public void Add(string source, IEnumerable<Guid> ids)
    {
        lock (gate)
        {
            foreach (var id in ids)
            {
                waiting.Add((source, id));
            }

            if (waiting.Count > 0 && signal.CurrentCount == 0)
            {
                signal.Release();
            }
        }
    }

    public bool HasWaiting
    {
        get
        {
            lock (gate)
            {
                return waiting.Count > 0;
            }
        }
    }

    public IReadOnlyCollection<(string Source, Guid Id)> TakeAll()
    {
        lock (gate)
        {
            var taken = waiting;
            waiting = [];
            return taken;
        }
    }

    public Task WaitAsync(TimeSpan atMost, CancellationToken cancellationToken) => signal.WaitAsync(atMost, cancellationToken);

    public void Dispose() => signal.Dispose();
}
