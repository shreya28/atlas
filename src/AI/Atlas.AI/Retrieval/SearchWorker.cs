using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Atlas.AI.Retrieval;

/// <summary>Runs the indexer: at once when something changes, and a full comparison every Ai:Search:CheckHours (0 turns it off, as in tests).</summary>
internal sealed partial class SearchWorker(IServiceScopeFactory scopes, ChangeQueue queue, IConfiguration configuration, TimeProvider clock, ILogger<SearchWorker> logger) : BackgroundService
{
    /// <summary>How soon vectors are tried again after the model did not answer.</summary>
    private static readonly TimeSpan Pause = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var hours = configuration.GetValue("Ai:Search:CheckHours", 6);
        if (hours <= 0)
        {
            return;
        }

        DateTimeOffset? compared = null;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var indexer = scope.ServiceProvider.GetRequiredService<SearchIndexer>();
                if (compared is null || clock.GetUtcNow() - compared >= TimeSpan.FromHours(hours))
                {
                    await indexer.ReconcileAsync(stoppingToken).ConfigureAwait(false);
                    compared = clock.GetUtcNow();
                }

                await indexer.ApplyChangesAsync(stoppingToken).ConfigureAwait(false);
                await indexer.EmbedMissingAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
#pragma warning disable CA1031 // Search falling behind must not stop the API; the next round tries again.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                LogFailed(ex);
                await Task.Delay(TimeSpan.FromSeconds(5), clock, stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }

            await queue.WaitAsync(Pause, stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "The search index could not be updated; will retry")]
    private partial void LogFailed(Exception ex);
}
