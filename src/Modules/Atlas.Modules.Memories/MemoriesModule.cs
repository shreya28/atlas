using Atlas.AI.Contracts;
using Atlas.Infrastructure.Persistence;
using Atlas.Modules.Memories.Features;
using Atlas.Modules.Memories.Media;
using Atlas.Modules.Memories.Persistence;
using Atlas.SharedKernel.Contracts;
using Atlas.SharedKernel.Privacy;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Atlas.Modules.Memories;

/// <summary>Travel journals, photos, videos and albums (M9). Private unless shared with a trip; never sent to an outside AI service (search uses a local model).</summary>
public static class MemoriesModule
{
    public static IServiceCollection AddMemoriesModule(this IServiceCollection services, string connectionString)
    {
        services.AddDbContext<MemoriesDbContext>((sp, o) => o
            .UseMemoriesPostgres(connectionString)
            .AddInterceptors(sp.GetRequiredService<AuditableInterceptor>()));
        services.AddScoped<MemoryAccess>();
        services.AddScoped<ShareNotices>();
        services.AddScoped<IPhotoLibrary, PhotoLibrary>();
        services.AddScoped<IMemoryCounts, MemoryCounts>();
        services.AddScoped<ISearchSource, EntrySearchSource>();
        services.AddScoped<ISearchSource, MediaSearchSource>();
        services.AddSingleton<PhotoTurn>();
        services.AddSingleton<MediaStore>();
        services.AddScoped<IPersonalDataContributor, MemoriesPersonalData>();
        services.AddScoped<ITripDataOwner, MemoriesTripData>();
        return services;
    }

    public static DbContextOptionsBuilder UseMemoriesPostgres(this DbContextOptionsBuilder builder, string connectionString) =>
        builder.UseAtlasPostgres(connectionString, MemoriesDbContext.Schema, typeof(MemoriesDbContext).Assembly);

    public static RouteGroupBuilder MapMemoriesEndpoints(this RouteGroupBuilder api)
    {
        MemoriesEndpoints.Map(api);
        return api;
    }
}
