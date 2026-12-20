using Atlas.Infrastructure;
using Atlas.Infrastructure.Persistence;
using Atlas.Infrastructure.Persistence.Platform;
using Atlas.MigrationService;
using Atlas.Modules.Identity.Persistence;

// One-shot process: applies every module's migrations, then exits. The API never migrates itself.
var builder = Host.CreateApplicationBuilder(args);
builder.AddServiceDefaults();

var connectionString = builder.Configuration.GetConnectionString("atlas")
    ?? throw new InvalidOperationException("Connection string 'atlas' is missing.");
builder.Services.AddAtlasCoreInfrastructure();
builder.Services.AddDbContext<PlatformDbContext>(o => o.UseAtlasPostgres(connectionString, PlatformDbContext.Schema));
builder.EnrichNpgsqlDbContext<PlatformDbContext>();
builder.Services.AddDbContext<IdentityModuleDbContext>(o => o.UseAtlasPostgres(connectionString, IdentityModuleDbContext.Schema, typeof(IdentityModuleDbContext).Assembly));
builder.EnrichNpgsqlDbContext<IdentityModuleDbContext>();
builder.Services.AddHostedService<MigrationWorker>();

await builder.Build().RunAsync().ConfigureAwait(false);
