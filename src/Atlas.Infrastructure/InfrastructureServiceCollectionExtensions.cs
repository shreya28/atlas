using Atlas.Infrastructure.Email;
using Atlas.Infrastructure.Persistence;
using Atlas.Infrastructure.Persistence.Platform;
using Atlas.SharedKernel.Auditing;
using Atlas.SharedKernel.Email;
using Atlas.SharedKernel.Time;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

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

    /// <summary>Web-host services: audit trail, data-protection key ring in the database, and queued email.</summary>
    public static IServiceCollection AddAtlasWebInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddHttpContextAccessor();
        services.AddSingleton<IpHasher>();
        services.AddScoped<IAuditTrail, DbAuditTrail>();

        services.AddDataProtection()
            .SetApplicationName("Atlas")
            .PersistKeysToDbContext<PlatformDbContext>();

        services.AddOptions<EmailOptions>()
            .Configure<IConfiguration>((o, config) => EmailOptions.Bind(o, config))
            .Validate(o => !string.IsNullOrWhiteSpace(o.Host), "No SMTP server configured. Set Email:Host (or run through Atlas.AppHost, which provides Mailpit).")
            .ValidateOnStart();
        services.AddSingleton<EmailChannel>();
        services.AddSingleton<IEmailSender>(sp => sp.GetRequiredService<EmailChannel>());
        services.AddHostedService<EmailDeliveryService>();
        return services;
    }
}
