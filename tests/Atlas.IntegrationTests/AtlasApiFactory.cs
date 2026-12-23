using Atlas.Infrastructure.Persistence;
using Atlas.Infrastructure.Persistence.Platform;
using Atlas.Modules.Destinations;
using Atlas.Modules.Destinations.Persistence;
using Atlas.Modules.Destinations.Seed;
using Atlas.Modules.Identity.Persistence;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using DotNet.Testcontainers.Images;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.Azurite;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(Atlas.IntegrationTests.AtlasApiFactory))]

namespace Atlas.IntegrationTests;

/// <summary>
/// The real API over real infrastructure in containers, the same images as local development:
/// PostGIS (database), Azurite (blob storage) and Mailpit (catches every email so tests can read it).
/// Requires Docker; without it the fixture fails loudly rather than skipping silently.
/// </summary>
public sealed class AtlasApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    // The same image as local development, built from the repository; after the first time Docker has it ready.
    private readonly IFutureDockerImage _database = new ImageFromDockerfileBuilder()
        .WithDockerfileDirectory(CommonDirectoryPath.GetGitDirectory(), "infrastructure/docker/postgres")
        .WithName("atlas-postgres:18")
        .WithCleanUp(false)
        .Build();

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("atlas-postgres:18")
        .WithDatabase("atlas")
        .WithUsername("atlas")
        .WithPassword("integration-tests-only")
        .Build();

    private readonly AzuriteContainer _azurite = new AzuriteBuilder("mcr.microsoft.com/azure-storage/azurite:3.38.0")
        .WithCommand("--skipApiVersionCheck")
        .Build();

    private readonly IContainer _mailpit = new ContainerBuilder("axllent/mailpit:v1.35.1")
        .WithPortBinding(1025, true)
        .WithPortBinding(8025, true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r.ForPort(8025).ForPath("/api/v1/info")))
        .Build();

    public string ConnectionString => _postgres.GetConnectionString();

    public Mailpit Mail { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        await _database.CreateAsync();
        await Task.WhenAll(_postgres.StartAsync(), _azurite.StartAsync(), _mailpit.StartAsync());
        Mail = new Mailpit(new Uri($"http://{_mailpit.Hostname}:{_mailpit.GetMappedPublicPort(8025)}"));

        // Migrate before the API starts, as the migration service does in every environment;
        // otherwise the API's startup (data protection keys) queries tables that don't exist yet.
        await using (var platform = new PlatformDbContext(Options<PlatformDbContext>(o => o.UseAtlasPostgres(ConnectionString, PlatformDbContext.Schema))))
        {
            await platform.Database.MigrateAsync();
        }

        await using (var identity = new IdentityModuleDbContext(Options<IdentityModuleDbContext>(o => o.UseAtlasPostgres(ConnectionString, IdentityModuleDbContext.Schema, typeof(IdentityModuleDbContext).Assembly))))
        {
            await identity.Database.MigrateAsync();
        }

        await using (var destinations = new DestinationsDbContext(Options<DestinationsDbContext>(o => o.UseDestinationsPostgres(ConnectionString))))
        {
            await destinations.Database.MigrateAsync();
        }

        await using (var trips = new Atlas.Modules.Trips.Persistence.TripsDbContext(Options<Atlas.Modules.Trips.Persistence.TripsDbContext>(o => Atlas.Modules.Trips.TripsModule.UseTripsPostgres(o, ConnectionString))))
        {
            await trips.Database.MigrateAsync();
        }

        await using (var planner = new Atlas.Modules.Planner.Persistence.PlannerDbContext(Options<Atlas.Modules.Planner.Persistence.PlannerDbContext>(o => Atlas.Modules.Planner.PlannerModule.UsePlannerPostgres(o, ConnectionString))))
        {
            await planner.Database.MigrateAsync();
        }

        await using (var notifications = new Atlas.Modules.Notifications.Persistence.NotificationsDbContext(Options<Atlas.Modules.Notifications.Persistence.NotificationsDbContext>(o => Atlas.Modules.Notifications.NotificationsModule.UseNotificationsPostgres(o, ConnectionString))))
        {
            await notifications.Database.MigrateAsync();
        }

        await using (var expenses = new Atlas.Modules.Expenses.Persistence.ExpensesDbContext(Options<Atlas.Modules.Expenses.Persistence.ExpensesDbContext>(o => Atlas.Modules.Expenses.ExpensesModule.UseExpensesPostgres(o, ConnectionString))))
        {
            await expenses.Database.MigrateAsync();
        }

        await using (var memories = new Atlas.Modules.Memories.Persistence.MemoriesDbContext(Options<Atlas.Modules.Memories.Persistence.MemoriesDbContext>(o => Atlas.Modules.Memories.MemoriesModule.UseMemoriesPostgres(o, ConnectionString))))
        {
            await memories.Database.MigrateAsync();
        }

        await using (var community = new Atlas.Modules.Community.Persistence.CommunityDbContext(Options<Atlas.Modules.Community.Persistence.CommunityDbContext>(o => Atlas.Modules.Community.CommunityModule.UseCommunityPostgres(o, ConnectionString))))
        {
            await community.Database.MigrateAsync();
        }

        await using (var intelligence = new Atlas.Modules.TravelIntelligence.Persistence.IntelligenceDbContext(Options<Atlas.Modules.TravelIntelligence.Persistence.IntelligenceDbContext>(o => Atlas.Modules.TravelIntelligence.TravelIntelligenceModule.UseIntelligencePostgres(o, ConnectionString))))
        {
            await intelligence.Database.MigrateAsync();
        }

        await using (var ai = new Atlas.AI.Persistence.AiDbContext(Options<Atlas.AI.Persistence.AiDbContext>(o => Atlas.AI.AiGatewayModule.UseAiPostgres(o, ConnectionString))))
        {
            await ai.Database.MigrateAsync();
        }

        await using var scope = Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<CatalogueSeeder>().SeedAsync();
    }

    private static DbContextOptions<T> Options<T>(Action<DbContextOptionsBuilder<T>> configure)
        where T : DbContext
    {
        var builder = new DbContextOptionsBuilder<T>();
        configure(builder);
        return builder.Options;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:atlas", ConnectionString);
        builder.UseSetting("ConnectionStrings:blobs", _azurite.GetConnectionString());
        builder.UseSetting("ConnectionStrings:mailpit", $"Endpoint=smtp://{_mailpit.Hostname}:{_mailpit.GetMappedPublicPort(1025)}");
        builder.UseSetting("App:PublicUrl", "http://localhost:5173");
        // Tests never call a real AI provider, even when a developer's user secrets hold a key.
        builder.UseSetting("Ai:Providers:Gemini:Enabled", "false");
        builder.UseSetting("Ai:Providers:Gemini:ApiKey", "");
        builder.UseSetting("Ai:Providers:OpenRouter:Enabled", "false");
        builder.UseSetting("Ai:Providers:OpenRouter:ApiKey", "");
        builder.UseSetting("Ai:Providers:Ollama:Enabled", "false");
        // High enough that the suite never trips it; one test lowers it to prove the limit works.
        builder.UseSetting("RateLimiting:AuthPermitPerMinute", "10000");
        builder.UseSetting("RateLimiting:GlobalPermitPerMinute", "100000");
        builder.UseSetting("RateLimiting:PlannerAiPermitPerMinute", "10000");
        // Check the session's security stamp on every request so revocation tests are deterministic.
        builder.UseSetting("Auth:SessionRevalidationInterval", "00:00:00");
        // Tests send due reminders themselves (ReminderDispatcher), so the timer stays off.
        builder.UseSetting("Trips:ReminderIntervalSeconds", "0");
        builder.UseSetting("Expenses:RatesIntervalHours", "0");
        // Tests never call the weather provider or GOV.UK; IntelligenceTests answers for both.
        builder.UseSetting("Intelligence:CheckMinutes", "0");
        builder.UseSetting("Weather:Enabled", "false");
        builder.UseSetting("RateLimiting:SearchPermitPerMinute", "10000");
        builder.UseSetting("RateLimiting:CommunityPermitPerMinute", "10000");
        // Tests bring the search index up to date themselves (SearchIndexer).
        builder.UseSetting("Ai:Search:CheckHours", "0");
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        Mail?.Dispose();
        await _postgres.DisposeAsync();
        await _azurite.DisposeAsync();
        await _mailpit.DisposeAsync();
    }
}
