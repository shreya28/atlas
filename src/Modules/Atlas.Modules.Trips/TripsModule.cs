using Atlas.Infrastructure.Persistence;
using Atlas.Modules.Trips.Documents;
using Atlas.Modules.Trips.Features;
using Atlas.Modules.Trips.Persistence;
using Atlas.Modules.Trips.Reminders;
using Atlas.Modules.Trips.Sharing;
using Atlas.SharedKernel.Privacy;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Atlas.Modules.Trips;

/// <summary>My Trips (M5): trips, the day-by-day plan, stays, journeys, private documents, packing and reminders. Group travel (M7): members, invitations, ideas and chat.</summary>
public static class TripsModule
{
    public static IServiceCollection AddTripsModule(this IServiceCollection services, string connectionString)
    {
        services.AddDbContext<TripsDbContext>((sp, o) => o
            .UseTripsPostgres(connectionString)
            .AddInterceptors(sp.GetRequiredService<AuditableInterceptor>()));
        services.AddScoped<DocumentStore>();
        services.AddScoped<Atlas.SharedKernel.Contracts.ITripDrafts, TripDrafts>();
        services.AddScoped<Atlas.SharedKernel.Contracts.ITripOutlines, TripOutlines>();
        services.AddScoped<Atlas.SharedKernel.Contracts.ITripWorkspace, TripWorkspace>();
        services.AddScoped<Atlas.SharedKernel.Contracts.ITripAudience, TripAudience>();
        services.AddScoped<Atlas.SharedKernel.Contracts.ITripDirectory, TripDirectory>();
        services.AddScoped<Atlas.SharedKernel.Contracts.ITripHistory, TripHistory>();
        services.AddScoped<MemberRemoval>();
        services.AddScoped<InvitationEmails>();
        services.AddScoped<InvitationRetention>();
        services.AddScoped<TripNotices>();
        services.AddScoped<ReminderDispatcher>();
        services.AddHostedService<ReminderWorker>();
        services.AddScoped<IPersonalDataContributor, TripsPersonalData>();
        return services;
    }

    /// <summary>Npgsql settings for this module's context. Used by the API and the migration service.</summary>
    public static DbContextOptionsBuilder UseTripsPostgres(this DbContextOptionsBuilder builder, string connectionString) =>
        builder.UseAtlasPostgres(connectionString, TripsDbContext.Schema, typeof(TripsDbContext).Assembly);

    public static RouteGroupBuilder MapTripsEndpoints(this RouteGroupBuilder api)
    {
        TripsEndpoints.Map(api);
        return api;
    }
}
