using System.Threading.RateLimiting;
using Atlas.AI.Contracts;
using Atlas.Infrastructure.Http;
using Atlas.Infrastructure.Persistence;
using Atlas.Modules.Planner.Assistant;
using Atlas.Modules.Planner.Evaluation;
using Atlas.Modules.Planner.Features;
using Atlas.Modules.Planner.Persistence;
using Atlas.SharedKernel.Contracts;
using Atlas.SharedKernel.Privacy;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Atlas.Modules.Planner;

/// <summary>The AI Trip Planner (M6): plans from a few preferences, changed by chat or by hand, then saved to My Trips.</summary>
public static class PlannerModule
{
    public static IServiceCollection AddPlannerModule(this IServiceCollection services, IConfiguration configuration, string connectionString)
    {
        services.AddDbContext<PlannerDbContext>((sp, o) => o
            .UsePlannerPostgres(connectionString)
            .AddInterceptors(sp.GetRequiredService<AuditableInterceptor>()));
        services.AddScoped<PlannerAi>();
        services.AddScoped<PlanWorkflow>();
        services.AddScoped<PlanStore>();
        services.AddScoped<TripAssistant>();
        services.AddScoped<ITripDataOwner, PlannerTripData>();
        services.AddSingleton<IAiConsentReader, PlannerConsentReader>();
        services.AddScoped<IPersonalDataContributor, PlannerPersonalData>();
        services.AddScoped<PlanEvaluator>();
        services.AddSingleton<EvaluationQueue>();
        services.AddHostedService<EvaluationWorker>();

        // Per person, not per address: the daily limit bounds cost, this one bounds bursts.
        var perMinute = configuration.GetValue("RateLimiting:PlannerAiPermitPerMinute", 6);
        services.Configure<RateLimiterOptions>(o => o.AddPolicy(PlannerEndpoints.AiRateLimitPolicy, ctx =>
            RateLimitPartition.GetTokenBucketLimiter(
                ctx.User.GetUserIdOrNull()?.ToString() ?? "guest",
                _ => new TokenBucketRateLimiterOptions { TokenLimit = perMinute, TokensPerPeriod = perMinute, ReplenishmentPeriod = TimeSpan.FromMinutes(1), QueueLimit = 0 })));
        return services;
    }

    public static DbContextOptionsBuilder UsePlannerPostgres(this DbContextOptionsBuilder builder, string connectionString) =>
        builder.UseAtlasPostgres(connectionString, PlannerDbContext.Schema, typeof(PlannerDbContext).Assembly);

    public static RouteGroupBuilder MapPlannerEndpoints(this RouteGroupBuilder api)
    {
        PlannerEndpoints.Map(api);
        return api;
    }
}
