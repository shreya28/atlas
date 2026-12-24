using Atlas.Infrastructure.Persistence;
using Atlas.Modules.Destinations.Features;
using Atlas.Modules.Destinations.Persistence;
using Atlas.Modules.Destinations.Seed;
using Atlas.SharedKernel.Privacy;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Atlas.Modules.Destinations;

/// <summary>The curated catalogue, search, saved places and collections (M3); the map, sights, visited places and routes (M4).</summary>
public static class DestinationsModule
{
    public static IServiceCollection AddDestinationsModule(this IServiceCollection services, string connectionString)
    {
        services.AddDbContext<DestinationsDbContext>(o => o.UseDestinationsPostgres(connectionString));
        services.AddScoped<CatalogueSql>();
        services.AddScoped<CatalogueSeeder>();
        services.AddScoped<Atlas.AI.Contracts.ISearchSource, PlaceSearchSource>();
        services.AddScoped<IPersonalDataContributor, DestinationsPersonalData>();
        services.AddScoped<Atlas.SharedKernel.Contracts.IPlaceDirectory, PlaceDirectory>();
        services.AddScoped<Atlas.SharedKernel.Contracts.IPlaceHistory, PlaceHistory>();
        return services;
    }

    /// <summary>Npgsql settings for this module's context, including PostGIS types. Used by the API and the migration service.</summary>
    public static DbContextOptionsBuilder UseDestinationsPostgres(this DbContextOptionsBuilder builder, string connectionString) =>
        builder.UseAtlasPostgres(connectionString, DestinationsDbContext.Schema, typeof(DestinationsDbContext).Assembly, npgsql => npgsql.UseNetTopologySuite());

    public static RouteGroupBuilder MapDestinationsEndpoints(this RouteGroupBuilder api)
    {
        DestinationsEndpoints.MapCatalogue(api);
        DestinationsEndpoints.MapSaved(api);
        return api;
    }
}
