using Atlas.Infrastructure.Persistence;
using Atlas.SharedKernel.Time;
using Microsoft.Extensions.DependencyInjection;

namespace Atlas.Infrastructure;

public static class InfrastructureServiceCollectionExtensions
{
    public static IServiceCollection AddAtlasCoreInfrastructure(this IServiceCollection services)
    {
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IClock, SystemClock>();
        services.AddScoped<AuditableInterceptor>();
        return services;
    }
}
