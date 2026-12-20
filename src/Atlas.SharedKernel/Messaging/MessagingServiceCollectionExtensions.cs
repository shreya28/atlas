using System.Reflection;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;

namespace Atlas.SharedKernel.Messaging;

public static class MessagingServiceCollectionExtensions
{
    /// <summary>Registers the sender, the validation behaviour, and every handler and validator found in <paramref name="assemblies"/>.</summary>
    public static IServiceCollection AddAtlasMessaging(this IServiceCollection services, params Assembly[] assemblies)
    {
        ArgumentNullException.ThrowIfNull(assemblies);
        services.AddScoped<ISender, Sender>();
        services.AddScoped(typeof(IPipelineBehavior<,>), typeof(ValidationBehavior<,>));

        foreach (var assembly in assemblies)
        {
            services.AddValidatorsFromAssembly(assembly, ServiceLifetime.Scoped, includeInternalTypes: true);
            var handlers = assembly.DefinedTypes
                .Where(t => t is { IsAbstract: false, IsInterface: false })
                .SelectMany(t => t.ImplementedInterfaces
                    .Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IRequestHandler<,>))
                    .Select(i => (Service: i, Implementation: t.AsType())));
            foreach (var (service, implementation) in handlers)
            {
                services.AddScoped(service, implementation);
            }
        }

        return services;
    }
}
