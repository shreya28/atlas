namespace Atlas.AI.Resilience;

/// <summary>
/// Lets identical requests that arrive while the first is still running share its answer, so a double click costs
/// one call. Finished answers are not kept. One caller leaving does not disturb the others; the work stops when
/// the last one has left.
/// </summary>
internal sealed class InFlightRequests
{
    private readonly Lock gate = new();
    private readonly Dictionary<(Type, string), Entry> running = [];

    private sealed record Entry(Task Work, CancellationTokenSource Stop)
    {
        public int Waiting { get; set; } = 1;
    }

    public async Task<T> RunAsync<T>(string key, Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var id = (typeof(T), key);
        Entry? entry;
        lock (gate)
        {
            if (running.TryGetValue(id, out entry) && !entry.Work.IsCompleted)
            {
                entry.Waiting++;
            }
            else
            {
                var stop = new CancellationTokenSource();
                entry = new Entry(Task.Run(() => work(stop.Token), CancellationToken.None), stop);
                running[id] = entry;
            }
        }

        try
        {
            return await ((Task<T>)entry.Work).WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            var last = false;
            lock (gate)
            {
                if (--entry.Waiting == 0)
                {
                    last = true;
                    if (running.TryGetValue(id, out var current) && ReferenceEquals(current, entry)) running.Remove(id);
                }
            }
            if (last)
            {
                if (!entry.Work.IsCompleted) await entry.Stop.CancelAsync().ConfigureAwait(false);
                _ = entry.Work.ContinueWith(
                    static (finished, state) =>
                    {
                        _ = finished.Exception; // Nobody is waiting any more; mark it as seen.
                        ((CancellationTokenSource)state!).Dispose();
                    },
                    entry.Stop, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }
        }
    }
}
