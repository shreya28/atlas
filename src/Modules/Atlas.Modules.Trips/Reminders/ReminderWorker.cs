using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Atlas.Modules.Trips.Reminders;

/// <summary>Checks for due reminders once a minute (Trips:ReminderIntervalSeconds; 0 turns the worker off, as in tests).</summary>
internal sealed partial class ReminderWorker(IServiceScopeFactory scopes, IConfiguration configuration, ILogger<ReminderWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var seconds = configuration.GetValue("Trips:ReminderIntervalSeconds", 60);
        if (seconds <= 0)
        {
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(seconds));
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                int sent;
                do
                {
                    await using var scope = scopes.CreateAsyncScope();
                    sent = await scope.ServiceProvider.GetRequiredService<ReminderDispatcher>().SendDueAsync(stoppingToken).ConfigureAwait(false);
                    if (sent > 0)
                    {
                        LogSent(sent);
                    }
                }
                while (sent == ReminderDispatcher.BatchSize && !stoppingToken.IsCancellationRequested);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // A database blip must not stop reminders for good; the next tick tries again.
                LogFailed(ex);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Sent {Count} trip reminders")]
    private partial void LogSent(int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Sending trip reminders failed; will retry")]
    private partial void LogFailed(Exception ex);
}
