using System.Threading.Channels;
using Atlas.AI.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Atlas.AI.Usage;

/// <summary>Takes a note of every AI call. It never waits and never fails, so keeping records can't slow down or break an answer.</summary>
public interface IUsageLog
{
    void Add(IReadOnlyList<UsageRecord> request);
}

/// <summary>Used when no database is configured.</summary>
internal sealed class NoUsageLog : IUsageLog
{
    public void Add(IReadOnlyList<UsageRecord> request)
    {
    }
}

/// <summary>Holds the notes until <see cref="UsageWriter"/> stores them. If the database is away for long, the newest are dropped and counted.</summary>
internal sealed class UsageLog : IUsageLog
{
    private readonly Channel<IReadOnlyList<UsageRecord>> queue = Channel.CreateBounded<IReadOnlyList<UsageRecord>>(new BoundedChannelOptions(10_000) { SingleReader = true });
    private int dropped;

    public ChannelReader<IReadOnlyList<UsageRecord>> Reader => queue.Reader;

    public void Add(IReadOnlyList<UsageRecord> request)
    {
        if (!queue.Writer.TryWrite(request)) Interlocked.Increment(ref dropped);
    }

    public int TakeDropped() => Interlocked.Exchange(ref dropped, 0);
}

/// <summary>Stores the notes a few at a time, and deletes those older than <see cref="KeepDays"/> once a day.</summary>
internal sealed partial class UsageWriter(IServiceScopeFactory scopes, UsageLog log, TimeProvider clock, ILogger<UsageWriter> logger) : BackgroundService
{
    public const int KeepDays = 90;
    private const int Batch = 200;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var tidied = DateTimeOffset.MinValue;
        while (!stoppingToken.IsCancellationRequested)
        {
            using var hourly = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
            hourly.CancelAfter(TimeSpan.FromHours(1));
            try
            {
                await log.Reader.WaitToReadAsync(hourly.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Time to tidy up, or to stop.
            }

            await StoreAsync(stoppingToken).ConfigureAwait(false);
            if (clock.GetUtcNow() - tidied >= TimeSpan.FromDays(1) && await TidyAsync(stoppingToken).ConfigureAwait(false)) tidied = clock.GetUtcNow();
        }

        using var last = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        await StoreAsync(last.Token).ConfigureAwait(false);
    }

    private async Task StoreAsync(CancellationToken cancellationToken)
    {
        var rows = new List<UsageRecord>();
        while (rows.Count < Batch && log.Reader.TryRead(out var request)) rows.AddRange(request);
        if (log.TakeDropped() is > 0 and var lost) LogDropped(lost);
        for (var tries = 1; rows.Count > 0; tries++)
        {
            try
            {
                // Not stopped by a shutdown: these rows are no longer in the queue, so this is their only chance.
                using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<AiDbContext>();
                db.UsageRecords.AddRange(rows);
                await db.SaveChangesAsync(limit.Token).ConfigureAwait(false);
                return;
            }
#pragma warning disable CA1031 // Records are worth a few tries, but never the API.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                if (tries == 3 || cancellationToken.IsCancellationRequested)
                {
                    LogFailed(ex, rows.Count);
                    return;
                }

                await Task.Delay(TimeSpan.FromSeconds(5 * tries), clock, cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
    }

    private async Task<bool> TidyAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            await DeleteOldAsync(scope.ServiceProvider.GetRequiredService<AiDbContext>(), clock.GetUtcNow(), cancellationToken).ConfigureAwait(false);
            return true;
        }
#pragma warning disable CA1031 // The next round tries again.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            if (!cancellationToken.IsCancellationRequested) LogTidyFailed(ex);
            return false;
        }
    }

    internal static Task<int> DeleteOldAsync(AiDbContext db, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var before = now.AddDays(-KeepDays);
        return db.UsageRecords.Where(r => r.At < before).ExecuteDeleteAsync(cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "{Count} AI usage records could not be stored")]
    private partial void LogFailed(Exception ex, int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Count} AI requests were not recorded because too many were waiting")]
    private partial void LogDropped(int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Old AI usage records could not be deleted; will retry")]
    private partial void LogTidyFailed(Exception ex);
}
