using Atlas.AI.Configuration;
using Atlas.AI.Contracts;
using Atlas.AI.Gateway;
using Atlas.AI.Persistence;
using Atlas.AI.Registry;
using Atlas.AI.Resilience;
using Atlas.AI.Retrieval;
using Atlas.AI.Routing;
using Atlas.AI.Spending;
using Atlas.AI.Usage;
using Atlas.Infrastructure.Persistence;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;

namespace Atlas.AI;

/// <summary>Registers the AI Gateway. Provider adapters register themselves as <see cref="IAiProvider"/> (AI-M2 on).</summary>
public static class AiGatewayModule
{
    public static IServiceCollection AddAiGateway(this IServiceCollection services, IConfiguration configuration, string connectionString)
    {
        services.AddAiOptions(configuration);
        services.AddDbContext<AiDbContext>(o => o.UseAiPostgres(connectionString));
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IModelRegistry, DatabaseModelRegistry>();
        services.AddScoped<ModelRegistrySeeder>();
        services.AddSingleton<ISpendLedger, DatabaseSpendLedger>();
        services.AddSingleton<UsageLog>();
        services.AddSingleton<IUsageLog>(sp => sp.GetRequiredService<UsageLog>());
        services.AddHostedService<UsageWriter>();
        services.AddScoped<IEvaluationLog, EvaluationLog>();
        services.AddAiGatewayCore();
        services.AddAiProviders();
        services.AddSingleton<ChangeQueue>();
        services.AddSingleton<EmbeddingSpace>();
        services.AddScoped<SearchIndexer>();
        services.AddScoped<ISearchIndex, SearchIndex>();
        services.AddHostedService<SearchWorker>();
        return services;
    }

    /// <summary>The figures of the admin dashboard (AI-M9).</summary>
    public static RouteGroupBuilder MapAiAdminEndpoints(this RouteGroupBuilder api)
    {
        AiAdminEndpoints.Map(api);
        return api;
    }

    /// <summary>The provider adapters. A provider without a key is skipped by the router, so registering it is always safe.</summary>
    public static IServiceCollection AddAiProviders(this IServiceCollection services)
    {
        services.AddSingleton<IAiProvider, Atlas.AI.Providers.Gemini.GeminiProvider>();
        services.AddSingleton<IAiProvider, Atlas.AI.Providers.OpenRouter.OpenRouterProvider>();
        services.AddSingleton<IAiProvider, Atlas.AI.Providers.Ollama.OllamaProvider>();
        services.TryAddSingleton<ISpendLedger, NoSpendLedger>();
        services.AddSingleton<IAiProvider, Atlas.AI.Providers.Grok.GrokProvider>();
        return services;
    }

    /// <summary>The "Ai" section, bound and checked when the app starts.</summary>
    public static IServiceCollection AddAiOptions(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<AiOptions>().Bind(configuration.GetSection(AiOptions.Section)).ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<AiOptions>, AiOptionsValidator>());
        return services;
    }

    /// <summary>Router and gateway, without choosing where the registry comes from (tests supply their own).</summary>
    public static IServiceCollection AddAiGatewayCore(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IAiConsentReader, NoConsentReader>();
        services.TryAddSingleton<IUsageLog, NoUsageLog>();
        services.AddSingleton<ProviderHealth>();
        services.AddSingleton<InFlightRequests>();
        services.AddSingleton<AiRouter>();
        services.AddSingleton<IAiGateway, AiGateway>();
        return services;
    }

    /// <summary>
    /// Adds ai.json (next to the program) just after the appsettings files, so environment variables and user
    /// secrets still override it: that is where keys come from.
    /// </summary>
    public static IConfigurationBuilder AddAtlasAiSettings(this IConfigurationBuilder configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var source = new JsonConfigurationSource
        {
            Path = "ai.json",
            Optional = false,
            ReloadOnChange = false,
            FileProvider = new PhysicalFileProvider(AppContext.BaseDirectory),
        };
        var lastJson = configuration.Sources.Select((s, i) => (s, i)).LastOrDefault(x => x.s is JsonConfigurationSource).i;
        var index = configuration.Sources.OfType<JsonConfigurationSource>().Any() ? lastJson + 1 : 0;
        configuration.Sources.Insert(index, source);
        return configuration;
    }

    /// <summary>What the migration service needs to keep ai.model_registry in line with ai.json.</summary>
    public static IServiceCollection AddAiRegistrySeeding(this IServiceCollection services, IConfiguration configuration, string connectionString)
    {
        services.AddAiOptions(configuration);
        services.AddDbContext<AiDbContext>(o => o.UseAiPostgres(connectionString));
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<ModelRegistrySeeder>();
        return services;
    }

    public static DbContextOptionsBuilder UseAiPostgres(this DbContextOptionsBuilder builder, string connectionString) =>
        builder.UseAtlasPostgres(connectionString, AiDbContext.Schema, typeof(AiDbContext).Assembly, npgsql => npgsql.UseVector());
}
