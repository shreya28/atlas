using Atlas.Infrastructure.Persistence;
using Atlas.Modules.Notifications.Features;
using Atlas.Modules.Notifications.Persistence;
using Atlas.SharedKernel.Contracts;
using Atlas.SharedKernel.Privacy;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Atlas.Modules.Notifications;

/// <summary>In-app notifications (M7). Other modules send them through <see cref="INotifier"/>.</summary>
public static class NotificationsModule
{
    public static IServiceCollection AddNotificationsModule(this IServiceCollection services, string connectionString)
    {
        services.AddDbContext<NotificationsDbContext>(o => o.UseNotificationsPostgres(connectionString));
        services.AddScoped<INotifier, Notifier>();
        services.AddScoped<IPersonalDataContributor, NotificationsPersonalData>();
        return services;
    }

    public static DbContextOptionsBuilder UseNotificationsPostgres(this DbContextOptionsBuilder builder, string connectionString) =>
        builder.UseAtlasPostgres(connectionString, NotificationsDbContext.Schema, typeof(NotificationsDbContext).Assembly);

    public static RouteGroupBuilder MapNotificationsEndpoints(this RouteGroupBuilder api)
    {
        NotificationsEndpoints.Map(api);
        return api;
    }
}
