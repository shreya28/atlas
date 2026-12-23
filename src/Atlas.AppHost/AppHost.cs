// Local development orchestration. `dotnet run --project src/Atlas.AppHost` starts everything
// and opens the Aspire dashboard (logs, traces, metrics).
var builder = DistributedApplication.CreateBuilder(args);

// PostgreSQL 18 with PostGIS and pgvector, the same image as compose and the tests.
var postgres = builder.AddPostgres("postgres")
    .WithDockerfile("../../infrastructure/docker/postgres")
    .WithDataVolume("atlas-postgres-data")
    .WithLifetime(ContainerLifetime.Persistent);
var atlasDb = postgres.AddDatabase("atlas");

var redis = builder.AddRedis("redis").WithLifetime(ContainerLifetime.Persistent);

var blobs = builder.AddAzureStorage("storage")
    .RunAsEmulator(e => e.WithDataVolume("atlas-azurite-data").WithLifetime(ContainerLifetime.Persistent))
    .AddBlobs("blobs");

var mail = builder.AddMailPit("mailpit");

var migrations = builder.AddDotnetProject("migrations", "../Atlas.MigrationService/Atlas.MigrationService.csproj")
    .WithReference(atlasDb)
    .WaitFor(atlasDb);

var api = builder.AddDotnetProject("api", "../Atlas.Api/Atlas.Api.csproj")
    .WithReference(atlasDb)
    .WithReference(redis)
    .WithReference(blobs)
    .WithReference(mail)
    .WaitForCompletion(migrations)
    .WithHttpHealthCheck("/health/ready");

var web = builder.AddViteApp("web", "../../frontend/atlas-web")
    .WithEnvironment("ATLAS_API_URL", api.GetEndpoint("http"))
    .WithReference(api)
    .WaitFor(api);

// Links in account emails point at the web app.
api.WithEnvironment("App__PublicUrl", web.GetEndpoint("http"));

await builder.Build().RunAsync().ConfigureAwait(false);
