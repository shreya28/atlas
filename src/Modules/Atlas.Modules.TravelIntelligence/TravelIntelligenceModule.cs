using Atlas.Infrastructure.Persistence;
using Atlas.Modules.TravelIntelligence.Advice;
using Atlas.Modules.TravelIntelligence.Features;
using Atlas.Modules.TravelIntelligence.Notices;
using Atlas.Modules.TravelIntelligence.Persistence;
using Atlas.Modules.TravelIntelligence.Weather;
using Atlas.SharedKernel.Contracts;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Atlas.Modules.TravelIntelligence;

/// <summary>Weather, links to official travel advice, distances and rough travel times (M11). Knows places, not people.</summary>
public static class TravelIntelligenceModule
{
    public static IServiceCollection AddTravelIntelligenceModule(this IServiceCollection services, string connectionString)
    {
        services.AddDbContext<IntelligenceDbContext>(o => o.UseIntelligencePostgres(connectionString));
        services.AddSingleton<WeatherSettings>();
        services.AddSingleton<ForecastGate>();
        services.AddHttpClient<OpenMeteo>((sp, http) =>
        {
            http.BaseAddress = sp.GetRequiredService<WeatherSettings>().BaseUrl;
            http.MaxResponseContentBufferSize = 1024 * 1024;
        });
        services.AddHttpClient<GovUkFeed>(http =>
        {
            http.BaseAddress = GovUkFeed.Home;
            http.MaxResponseContentBufferSize = 4 * 1024 * 1024;
        });
        services.AddScoped<ForecastBook>();
        services.AddScoped<TravelAdvice>();
        services.AddScoped<ITravelFacts, TravelFacts>();
        services.AddScoped<WeatherNotices>();
        services.AddScoped<ITripDataOwner, IntelligenceTripData>();
        services.AddHostedService<IntelligenceWorker>();
        return services;
    }

    public static DbContextOptionsBuilder UseIntelligencePostgres(this DbContextOptionsBuilder builder, string connectionString) =>
        builder.UseAtlasPostgres(connectionString, IntelligenceDbContext.Schema, typeof(IntelligenceDbContext).Assembly);

    public static RouteGroupBuilder MapTravelIntelligenceEndpoints(this RouteGroupBuilder api)
    {
        IntelligenceEndpoints.Map(api);
        return api;
    }
}
