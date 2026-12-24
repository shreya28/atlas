using Atlas.AI;
using System.Threading.RateLimiting;
using Asp.Versioning;
using Atlas.Api.Features.Meta;
using Atlas.Api.Infrastructure;
using Atlas.Infrastructure.Http;
using Atlas.Infrastructure;
using Atlas.Infrastructure.Persistence;
using Atlas.Infrastructure.Persistence.Platform;
using Atlas.Modules.Destinations;
using Atlas.Modules.Destinations.Persistence;
using Atlas.Infrastructure.Live;
using Atlas.Modules.Expenses;
using Atlas.Modules.Memories;
using Atlas.Modules.Community;
using Atlas.Modules.Statistics;
using Atlas.Modules.TravelIntelligence;
using Atlas.Modules.TravelIntelligence.Persistence;
using Atlas.Modules.Expenses.Persistence;
using Atlas.Modules.Memories.Persistence;
using Atlas.Modules.Community.Persistence;
using Atlas.Modules.Notifications;
using Atlas.Modules.Notifications.Persistence;
using Atlas.Modules.Planner;
using Atlas.Modules.Planner.Persistence;
using Atlas.Modules.Trips;
using Atlas.Modules.Trips.Persistence;
using Atlas.Modules.Identity;
using Atlas.Modules.Identity.Persistence;
using Atlas.SharedKernel.Messaging;
using Microsoft.EntityFrameworkCore;
using Scalar.AspNetCore;
using Serilog;
using Serilog.Events;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.Services.AddSerilog((services, logger) => logger
    .ReadFrom.Configuration(builder.Configuration)
    .Enrich.FromLogContext()
    .WriteTo.Console(formatProvider: System.Globalization.CultureInfo.InvariantCulture));

// ---- Persistence ----
var connectionString = builder.Configuration.GetConnectionString("atlas")
    ?? throw new InvalidOperationException("Connection string 'atlas' is missing. Run through Atlas.AppHost, or set ConnectionStrings__atlas.");
builder.Services.AddAtlasCoreInfrastructure();
builder.Services.AddDbContext<PlatformDbContext>((sp, options) => options
    .UseAtlasPostgres(connectionString, PlatformDbContext.Schema)
    .AddInterceptors(sp.GetRequiredService<AuditableInterceptor>()));
builder.EnrichNpgsqlDbContext<PlatformDbContext>();
if (string.IsNullOrWhiteSpace(builder.Configuration[InfrastructureServiceCollectionExtensions.FilesPath]))
{
    builder.AddAzureBlobServiceClient("blobs");
}

builder.Services.AddAtlasWebInfrastructure(builder.Configuration);
builder.Services.AddLiveUpdates();

// ---- Modules ----
builder.Services.AddIdentityModule(builder.Configuration, builder.Environment, connectionString);
builder.EnrichNpgsqlDbContext<IdentityModuleDbContext>();
builder.Services.AddDestinationsModule(connectionString);
builder.EnrichNpgsqlDbContext<DestinationsDbContext>();
builder.Services.AddTripsModule(connectionString);
builder.EnrichNpgsqlDbContext<TripsDbContext>();
builder.Services.AddPlannerModule(builder.Configuration, connectionString);
builder.EnrichNpgsqlDbContext<PlannerDbContext>();

builder.Services.AddNotificationsModule(connectionString);
builder.EnrichNpgsqlDbContext<NotificationsDbContext>();
builder.Services.AddExpensesModule(connectionString);
builder.Services.AddMemoriesModule(connectionString);
builder.Services.AddCommunityModule(connectionString);
builder.Services.AddTravelIntelligenceModule(connectionString);
builder.EnrichNpgsqlDbContext<ExpensesDbContext>();
builder.EnrichNpgsqlDbContext<MemoriesDbContext>();
builder.EnrichNpgsqlDbContext<CommunityDbContext>();
builder.EnrichNpgsqlDbContext<IntelligenceDbContext>();

// ---- AI Gateway: after the modules, so that the planner's consent reader is the one it uses ----
builder.Configuration.AddAtlasAiSettings();
builder.Services.AddAiGateway(builder.Configuration, connectionString);
builder.EnrichNpgsqlDbContext<Atlas.AI.Persistence.AiDbContext>();

// ---- Application ----
builder.Services.AddAtlasMessaging(typeof(Program).Assembly, typeof(IdentityModule).Assembly, typeof(DestinationsModule).Assembly, typeof(TripsModule).Assembly, typeof(PlannerModule).Assembly, typeof(NotificationsModule).Assembly, typeof(ExpensesModule).Assembly, typeof(MemoriesModule).Assembly, typeof(CommunityModule).Assembly, typeof(TravelIntelligenceModule).Assembly, typeof(StatisticsModule).Assembly, typeof(AiGatewayModule).Assembly);

// ---- HTTP surface ----
builder.Services.AddExceptionHandler<Atlas.Infrastructure.Http.UnhandledExceptionLogger>();
builder.Services.AddProblemDetails(o => o.CustomizeProblemDetails = ctx =>
    ctx.ProblemDetails.Extensions["traceId"] = System.Diagnostics.Activity.Current?.Id ?? ctx.HttpContext.TraceIdentifier);
builder.Services.AddApiVersioning(o =>
    {
        o.DefaultApiVersion = new ApiVersion(1);
        o.ReportApiVersions = true;
        o.ApiVersionReader = new UrlSegmentApiVersionReader();
    })
    .AddApiExplorer(o =>
    {
        o.GroupNameFormat = "'v'VVV";
        o.SubstituteApiVersionInUrl = true;
    })
    .AddOpenApi();

builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    var perMinute = builder.Configuration.GetValue("RateLimiting:GlobalPermitPerMinute", 600);
    // One page can show 60 photos, and each is a request: counted apart, they can't use up what everything else needs.
    var mediaPerMinute = builder.Configuration.GetValue("RateLimiting:MediaReadPermitPerMinute", 6000);
    o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
    {
        if (ctx.Request.Path.StartsWithSegments("/health"))
        {
            return RateLimitPartition.GetNoLimiter("health");
        }

        var address = ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        var isMedia = HttpMethods.IsGet(ctx.Request.Method) && ((ctx.Request.Path.StartsWithSegments("/api/v1/media", out var rest) && rest.HasValue) || ctx.Request.Path.StartsWithSegments("/api/v1/community/photos"));
        return RateLimitPartition.GetFixedWindowLimiter(
            isMedia ? $"media {address}" : address,
            _ => new FixedWindowRateLimiterOptions { PermitLimit = isMedia ? mediaPerMinute : perMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 });
    });
    // Each search asks the local model once, so it is limited apart, by person or, signed out, by address.
    var searchesPerMinute = builder.Configuration.GetValue("RateLimiting:SearchPermitPerMinute", 60);
    o.AddPolicy(SearchRateLimit.Policy, ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.User.GetUserIdOrNull()?.ToString() ?? ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = searchesPerMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    var communityPerMinute = builder.Configuration.GetValue("RateLimiting:CommunityPermitPerMinute", 20);
    o.AddPolicy(CommunityRules.RateLimitPolicy, ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.User.GetUserIdOrNull()?.ToString() ?? ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = communityPerMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    o.OnRejected = async (context, ct) =>
    {
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
        {
            context.HttpContext.Response.Headers.RetryAfter = ((int)retryAfter.TotalSeconds).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        await TypedResults.Problem(detail: "Too many requests. Wait a moment and try again.", statusCode: 429,
            extensions: new Dictionary<string, object?> { ["errorCode"] = "rate_limited" }).ExecuteAsync(context.HttpContext).ConfigureAwait(false);
    };
});

var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p.WithOrigins(allowedOrigins).AllowAnyHeader().AllowAnyMethod().AllowCredentials()));

var app = builder.Build();

app.UseReverseProxy(builder.Configuration);
app.UseExceptionHandler();
app.UseStatusCodePages();
if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
}

app.UseMiddleware<SecurityHeadersMiddleware>();
app.UseSerilogRequestLogging(o => o.GetLevel = (ctx, _, ex) =>
    // A client that hung up mid-response is not a server failure; keep error level for real ones.
    ctx.RequestAborted.IsCancellationRequested ? LogEventLevel.Debug
    : ex is not null || ctx.Response.StatusCode >= 500 ? LogEventLevel.Error
    : LogEventLevel.Information);
app.UseCors();
app.UseLiveOriginCheck(allowedOrigins);
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
app.UseAtlasAntiforgery();

// API docs are for local development and tests only; never exposed in Staging or Production.
if (app.Environment.IsDevelopment() || app.Environment.IsEnvironment("Testing"))
{
    app.MapOpenApi().WithDocumentPerVersion();
    app.MapScalarApiReference(o => o.WithTitle("Atlas API"));
}

var versions = app.NewApiVersionSet().HasApiVersion(new ApiVersion(1)).ReportApiVersions().Build();
var v1 = app.MapGroup("/api/v{version:apiVersion}").WithApiVersionSet(versions);
v1.MapMetaEndpoints();
v1.MapIdentityEndpoints();
v1.MapDestinationsEndpoints();
v1.MapTripsEndpoints();
v1.MapPlannerEndpoints();
v1.MapNotificationsEndpoints();
v1.MapExpensesEndpoints();
v1.MapMemoriesEndpoints();
v1.MapCommunityEndpoints();
v1.MapTravelIntelligenceEndpoints();
v1.MapStatisticsEndpoints();
v1.MapAiAdminEndpoints();
app.MapLiveUpdates();

app.MapDefaultEndpoints();

await app.RunAsync().ConfigureAwait(false);

#pragma warning disable CA1515 // public so WebApplicationFactory<Program> can reach it
public partial class Program;
#pragma warning restore CA1515
