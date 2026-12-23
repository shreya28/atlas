using Atlas.Infrastructure.Persistence;
using Atlas.Modules.Community.Features;
using Atlas.Modules.Community.Persistence;
using Atlas.Modules.Community.Photos;
using Atlas.SharedKernel.Privacy;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Atlas.Modules.Community;

/// <summary>Posts, guides, shared itineraries, follows, comments, collections and moderation (M10). The only module whose content strangers can see.</summary>
public static class CommunityModule
{
    public static IServiceCollection AddCommunityModule(this IServiceCollection services, string connectionString)
    {
        services.AddDbContext<CommunityDbContext>((sp, o) => o
            .UseCommunityPostgres(connectionString)
            .AddInterceptors(sp.GetRequiredService<AuditableInterceptor>()));
        services.AddScoped<CommunityAccess>();
        services.AddScoped<PostReader>();
        services.AddSingleton<PostPhotoStore>();
        services.AddScoped<IPersonalDataContributor, CommunityPersonalData>();
        return services;
    }

    public static DbContextOptionsBuilder UseCommunityPostgres(this DbContextOptionsBuilder builder, string connectionString) =>
        builder.UseAtlasPostgres(connectionString, CommunityDbContext.Schema, typeof(CommunityDbContext).Assembly);

    public static RouteGroupBuilder MapCommunityEndpoints(this RouteGroupBuilder api)
    {
        CommunityEndpoints.Map(api);
        return api;
    }
}
