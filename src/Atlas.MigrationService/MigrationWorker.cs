using System.Diagnostics;
using Atlas.Infrastructure.Persistence.Platform;
using Atlas.Modules.Identity.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Atlas.MigrationService;

internal sealed partial class MigrationWorker(IServiceProvider services, IHostApplicationLifetime lifetime, ILogger<MigrationWorker> logger) : BackgroundService
{
    internal static readonly ActivitySource Source = new("Atlas.Migrations");

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var activity = Source.StartActivity("Migrate database");
        try
        {
            await using var scope = services.CreateAsyncScope();
            // Order matters once modules reference identity.users: platform first, then identity, then the rest.
            DbContext[] contexts =
            [
                scope.ServiceProvider.GetRequiredService<PlatformDbContext>(),
                scope.ServiceProvider.GetRequiredService<IdentityModuleDbContext>(),
            ];
            foreach (var context in contexts)
            {
                var strategy = context.Database.CreateExecutionStrategy();
                await strategy.ExecuteAsync(() => context.Database.MigrateAsync(stoppingToken)).ConfigureAwait(false);
                LogMigrated(logger, context.GetType().Name);
            }
        }
        catch (Exception ex)
        {
            activity?.AddException(ex);
            LogFailed(logger, ex);
            Environment.ExitCode = 1;
            throw;
        }
        finally
        {
            lifetime.StopApplication();
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Applied migrations for {Context}")]
    private static partial void LogMigrated(ILogger logger, string context);

    [LoggerMessage(Level = LogLevel.Error, Message = "Database migration failed")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
