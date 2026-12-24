using System.Diagnostics;
using Atlas.Infrastructure.Persistence.Platform;
using Atlas.Modules.Destinations.Persistence;
using Atlas.Modules.Destinations.Seed;
using Atlas.Modules.Identity.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Atlas.MigrationService;

internal sealed partial class MigrationWorker(IServiceProvider services, IHostApplicationLifetime lifetime, IConfiguration configuration, ILogger<MigrationWorker> logger) : BackgroundService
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
                scope.ServiceProvider.GetRequiredService<Atlas.Modules.Planner.Persistence.PlannerDbContext>(),
                scope.ServiceProvider.GetRequiredService<Atlas.Modules.Notifications.Persistence.NotificationsDbContext>(),
                scope.ServiceProvider.GetRequiredService<Atlas.Modules.Expenses.Persistence.ExpensesDbContext>(),
                scope.ServiceProvider.GetRequiredService<Atlas.Modules.Memories.Persistence.MemoriesDbContext>(),
                scope.ServiceProvider.GetRequiredService<Atlas.Modules.Community.Persistence.CommunityDbContext>(),
                scope.ServiceProvider.GetRequiredService<Atlas.Modules.TravelIntelligence.Persistence.IntelligenceDbContext>(),
                scope.ServiceProvider.GetRequiredService<Atlas.AI.Persistence.AiDbContext>(),
            ];
            foreach (var context in contexts)
            {
                var strategy = context.Database.CreateExecutionStrategy();
                await strategy.ExecuteAsync(() => context.Database.MigrateAsync(stoppingToken)).ConfigureAwait(false);
                LogMigrated(logger, context.GetType().Name);
            }

            if (configuration["AppAccount:Name"] is { Length: > 0 } account)
            {
                var password = configuration["AppAccount:Password"] is { Length: > 0 } p ? p : throw new InvalidOperationException("AppAccount:Password is missing.");
                await AppAccount.ApplyAsync((PlatformDbContext)contexts[0], account, password, contexts.Select(c => c.Model.GetDefaultSchema()!), stoppingToken).ConfigureAwait(false);
                LogAccount(logger, account);
            }

            var seeder = scope.ServiceProvider.GetRequiredService<CatalogueSeeder>();
            var places = await seeder.SeedAsync(stoppingToken).ConfigureAwait(false);
            LogSeeded(logger, places);

            var (added, updated, deprecated) = await scope.ServiceProvider.GetRequiredService<Atlas.AI.Registry.ModelRegistrySeeder>().SeedAsync(stoppingToken).ConfigureAwait(false);
            LogModels(logger, added, updated, deprecated);

            // For an operator: --Moderators:Grant=somebody@example.com, or --Moderators:Revoke=. The same with Admins. See "Moderators and admins" in docs/ENVIRONMENT_AND_DEPENDENCIES.md.
            foreach (var (key, admin, grant) in new[] { ("Moderators:Grant", false, true), ("Moderators:Revoke", false, false), ("Admins:Grant", true, true), ("Admins:Revoke", true, false) })
            {
                if (configuration[key] is { Length: > 0 } email)
                {
                    var identity = scope.ServiceProvider.GetRequiredService<IdentityModuleDbContext>();
                    var done = await (admin
                        ? Atlas.Modules.Identity.Features.RoleGrants.SetAdminAsync(identity, email, grant, stoppingToken)
                        : Atlas.Modules.Identity.Features.RoleGrants.SetModeratorAsync(identity, email, grant, stoppingToken)).ConfigureAwait(false);
                    LogRole(logger, key, done ? "done" : "no confirmed account has that address");
                }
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

    [LoggerMessage(Level = LogLevel.Information, Message = "Database account {Account} is up to date")]
    private static partial void LogAccount(ILogger logger, string account);

    [LoggerMessage(Level = LogLevel.Information, Message = "Destination catalogue up to date: {Places} places")]
    private static partial void LogSeeded(ILogger logger, int places);

    [LoggerMessage(Level = LogLevel.Information, Message = "AI model registry: {Added} added, {Updated} updated, {Deprecated} marked deprecated")]
    private static partial void LogModels(ILogger logger, int added, int updated, int deprecated);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Request}: {Outcome}")]
    private static partial void LogRole(ILogger logger, string request, string outcome);

    [LoggerMessage(Level = LogLevel.Error, Message = "Database migration failed")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
