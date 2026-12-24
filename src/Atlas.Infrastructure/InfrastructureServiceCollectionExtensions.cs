using System.Security.Cryptography.X509Certificates;
using Atlas.Infrastructure.Email;
using Atlas.Infrastructure.Files;
using Atlas.Infrastructure.Persistence;
using Atlas.Infrastructure.Persistence.Platform;
using Atlas.SharedKernel.Auditing;
using Atlas.SharedKernel.Email;
using Atlas.SharedKernel.Files;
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

    /// <summary>The folder for uploaded files. Without it they go to blob storage.</summary>
    public const string FilesPath = "Files:Path";

    /// <summary>Web-host services: audit trail, data-protection key ring in the database, uploaded files and queued email.</summary>
    public static IServiceCollection AddAtlasWebInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddHttpContextAccessor();
        services.AddSingleton<IpHasher>();
        services.AddScoped<IAuditTrail, DbAuditTrail>();

        ArgumentNullException.ThrowIfNull(configuration);
        var keys = services.AddDataProtection()
            .SetApplicationName("Atlas")
            .PersistKeysToDbContext<PlatformDbContext>();
        // With a certificate, somebody who gets hold of the database alone can't make session cookies or read queued emails.
        if (configuration["DataProtection:CertificatePath"] is { Length: > 0 } certificate)
        {
            keys.ProtectKeysWithCertificate(X509CertificateLoader.LoadPkcs12FromFile(certificate, configuration["DataProtection:CertificatePassword"]));
        }

        if (configuration[FilesPath] is { Length: > 0 } folder)
        {
            var disk = new DiskFileStore(folder);
            services.AddSingleton<IFileStore>(disk);
            services.AddHealthChecks().AddCheck("files", disk);
        }
        else
        {
            services.AddSingleton<IFileStore, BlobFileStore>();
        }

        services.AddOptions<EmailOptions>()
            .Configure<IConfiguration>((o, config) => EmailOptions.Bind(o, config))
            .Validate(o => !string.IsNullOrWhiteSpace(o.Host), "No SMTP server configured. Set Email:Host (or run through Atlas.AppHost, which provides Mailpit).")
            .ValidateOnStart();
        services.AddHealthChecks().AddCheck<EmailHealthCheck>("email");
        services.AddSingleton<SmtpMailer>();
        services.AddSingleton<EmailChannel>();
        services.AddSingleton<IEmailSender>(sp => sp.GetRequiredService<EmailChannel>());
        services.AddSingleton<EmailDeliveryService>();
        services.AddHostedService(sp => sp.GetRequiredService<EmailDeliveryService>());
        return services;
    }
}
