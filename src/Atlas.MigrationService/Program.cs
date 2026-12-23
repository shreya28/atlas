using Atlas.AI;
using Atlas.Infrastructure;
using Atlas.Infrastructure.Persistence;
using Atlas.Infrastructure.Persistence.Platform;
using Atlas.MigrationService;
using Atlas.Modules.Destinations;
using Atlas.Modules.Destinations.Persistence;
using Atlas.Modules.Destinations.Seed;
using Atlas.Modules.Identity.Persistence;

// One-shot process: applies every module's migrations, seeds reference data, then exits. The API never migrates itself.
var builder = Host.CreateApplicationBuilder(args);
builder.AddServiceDefaults();

var connectionString = builder.Configuration.GetConnectionString("atlas")
    ?? throw new InvalidOperationException("Connection string 'atlas' is missing.");
builder.Services.AddAtlasCoreInfrastructure();
builder.Services.AddDbContext<PlatformDbContext>(o => o.UseAtlasPostgres(connectionString, PlatformDbContext.Schema));
builder.EnrichNpgsqlDbContext<PlatformDbContext>();
builder.Services.AddDbContext<IdentityModuleDbContext>(o => o.UseAtlasPostgres(connectionString, IdentityModuleDbContext.Schema, typeof(IdentityModuleDbContext).Assembly));
builder.EnrichNpgsqlDbContext<IdentityModuleDbContext>();
builder.Services.AddDbContext<DestinationsDbContext>(o => o.UseDestinationsPostgres(connectionString));
builder.EnrichNpgsqlDbContext<DestinationsDbContext>();
builder.Services.AddDbContext<Atlas.Modules.Trips.Persistence.TripsDbContext>(o => Atlas.Modules.Trips.TripsModule.UseTripsPostgres(o, connectionString));
builder.EnrichNpgsqlDbContext<Atlas.Modules.Trips.Persistence.TripsDbContext>();
builder.Services.AddDbContext<Atlas.Modules.Planner.Persistence.PlannerDbContext>(o => Atlas.Modules.Planner.PlannerModule.UsePlannerPostgres(o, connectionString));
builder.EnrichNpgsqlDbContext<Atlas.Modules.Planner.Persistence.PlannerDbContext>();
builder.Services.AddDbContext<Atlas.Modules.Notifications.Persistence.NotificationsDbContext>(o => Atlas.Modules.Notifications.NotificationsModule.UseNotificationsPostgres(o, connectionString));
builder.EnrichNpgsqlDbContext<Atlas.Modules.Notifications.Persistence.NotificationsDbContext>();
builder.Services.AddDbContext<Atlas.Modules.Expenses.Persistence.ExpensesDbContext>(o => Atlas.Modules.Expenses.ExpensesModule.UseExpensesPostgres(o, connectionString));
builder.Services.AddDbContext<Atlas.Modules.Memories.Persistence.MemoriesDbContext>(o => Atlas.Modules.Memories.MemoriesModule.UseMemoriesPostgres(o, connectionString));
builder.Services.AddDbContext<Atlas.Modules.Community.Persistence.CommunityDbContext>(o => Atlas.Modules.Community.CommunityModule.UseCommunityPostgres(o, connectionString));
builder.Services.AddDbContext<Atlas.Modules.TravelIntelligence.Persistence.IntelligenceDbContext>(o => Atlas.Modules.TravelIntelligence.TravelIntelligenceModule.UseIntelligencePostgres(o, connectionString));
builder.EnrichNpgsqlDbContext<Atlas.Modules.Expenses.Persistence.ExpensesDbContext>();
builder.EnrichNpgsqlDbContext<Atlas.Modules.Memories.Persistence.MemoriesDbContext>();
builder.EnrichNpgsqlDbContext<Atlas.Modules.Community.Persistence.CommunityDbContext>();
builder.EnrichNpgsqlDbContext<Atlas.Modules.TravelIntelligence.Persistence.IntelligenceDbContext>();
builder.Configuration.AddAtlasAiSettings();
builder.Services.AddAiRegistrySeeding(builder.Configuration, connectionString);
builder.EnrichNpgsqlDbContext<Atlas.AI.Persistence.AiDbContext>();
builder.Services.AddScoped<CatalogueSeeder>();
builder.Services.AddHostedService<MigrationWorker>();

await builder.Build().RunAsync().ConfigureAwait(false);
