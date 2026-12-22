using System.Diagnostics;
using Atlas.Infrastructure.Persistence.Platform;
using Atlas.Modules.Destinations.Persistence;
using Atlas.Modules.Destinations.Seed;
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
                scope.ServiceProvider.GetRequiredService<DestinationsDbContext>(),
                scope.ServiceProvider.GetRequiredService<Atlas.Modules.Trips.Persistence.TripsDbContext>(),
            ];
            foreach (var context in contexts)
            {
                var strategy = context.Database.CreateExecutionStrategy();
                await strategy.ExecuteAsync(() => context.Database.MigrateAsync(stoppingToken)).ConfigureAwait(false);
                LogMigrated(logger, context.GetType().Name);
            }

            var seeder = scope.ServiceProvider.GetRequiredService<CatalogueSeeder>();
            var places = await seeder.SeedAsync(stoppingToken).ConfigureAwait(false);
            LogSeeded(logger, places);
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

    [LoggerMessage(Level = LogLevel.Information, Message = "Destination catalogue up to date: {Places} places")]
    private static partial void LogSeeded(ILogger logger, int places);

    [LoggerMessage(Level = LogLevel.Error, Message = "Database migration failed")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
