using Atlas.AI.Configuration;
using Atlas.AI.Contracts;
using Atlas.AI.Gateway;
using Atlas.AI.Policy;
using Atlas.AI.Registry;
using Atlas.AI.Resilience;
using Microsoft.Extensions.Options;

namespace Atlas.AI.Routing;

public enum ExclusionReason
{
    /// <summary>Named in routing but switched off.</summary>
    Disabled,

    /// <summary>A cloud provider without a key.</summary>
    MissingCredentials,

    /// <summary>A paid provider without a budget or a confirmed free allowance (the Grok guard).</summary>
    NeedsBudget,

    /// <summary>No adapter for this provider is installed yet.</summary>
    NoAdapter,

    /// <summary>The data policy does not allow this provider to see the request.</summary>
    Policy,

    /// <summary>The provider has no model that can do the task (capabilities, status or the free-only rule).</summary>
    NoSuitableModel,

    /// <summary>It has just failed several times in a row and is being left alone for a moment.</summary>
    CircuitOpen,

    /// <summary>It is at its limit for the minute, or asked us to wait.</summary>
    CoolingDown,

    /// <summary>Its daily or longer allowance is used up.</summary>
    QuotaUsedUp,
}

/// <summary><paramref name="AfterSkipped"/>: a model that should have come first was left out because it is unwell or used up.</summary>
public sealed record RouteCandidate(string Provider, string Model, IAiProvider Adapter, ModelRecord Record, bool AfterSkipped = false)
{
    /// <summary>"Provider/model", as in <see cref="AiEmbedRequest.Model"/>.</summary>
    public string Key => $"{Provider}/{Model}";
}

public sealed record RouteExclusion(string Provider, ExclusionReason Reason, string Detail);

/// <summary>Who will be tried, in order, and why everyone else was left out.</summary>
public sealed record RoutePlan(IReadOnlyList<RouteCandidate> Candidates, IReadOnlyList<RouteExclusion> Exclusions)
{
    /// <summary>Somebody could have answered, but is unwell or used up at the moment.</summary>
    public bool AnyTemporarilyOut => Exclusions.Any(e => e.Reason is ExclusionReason.CircuitOpen or ExclusionReason.CoolingDown or ExclusionReason.QuotaUsedUp);
}

/// <summary>
/// Turns a task into an ordered list of provider and model pairs: the configured provider order, minus providers
/// that are off, unpaid-for, not allowed to see the data, or without a capable model, and minus models that
/// <see cref="ProviderHealth"/> says to leave alone for now. Within a provider, Active
/// models come before Degraded ones.
/// </summary>
public sealed class AiRouter(IOptionsMonitor<AiOptions> options, IModelRegistry registry, IEnumerable<IAiProvider> adapters, ProviderHealth health)
{
    public async Task<RoutePlan> PlanAsync(string task, DataClass dataClass, AiConsent consent, CancellationToken cancellationToken)
    {
        if (!AiTaskCatalog.All.TryGetValue(task, out var requirement))
            throw new ArgumentException($"Unknown AI task '{task}'.", nameof(task));

        var config = options.CurrentValue;
        var models = await registry.GetModelsAsync(cancellationToken).ConfigureAwait(false);
        var candidates = new List<RouteCandidate>();
        var exclusions = new List<RouteExclusion>();
        var skipped = false;
        var route = config.Routing.TryGetValue(task, out var order) ? order : [];

        foreach (var providerName in route)
        {
            if (!config.Providers.TryGetValue(providerName, out var provider) || !provider.Enabled)
            {
                exclusions.Add(new(providerName, ExclusionReason.Disabled, "Switched off in Ai:Providers."));
                continue;
            }
            if (provider.RequiresBudget && provider.MonthlyBudgetUsd <= 0 && !provider.FreeAllowanceVerified)
            {
                exclusions.Add(new(providerName, ExclusionReason.NeedsBudget, "A paid provider needs MonthlyBudgetUsd above 0 or a confirmed free allowance."));
                continue;
            }
            if (!provider.IsLocal && string.IsNullOrWhiteSpace(provider.ApiKey))
            {
                exclusions.Add(new(providerName, ExclusionReason.MissingCredentials, "No API key is configured."));
                continue;
            }
            var adapter = adapters.FirstOrDefault(a => string.Equals(a.Name, providerName, StringComparison.OrdinalIgnoreCase));
            if (adapter is null)
            {
                exclusions.Add(new(providerName, ExclusionReason.NoAdapter, "No adapter is installed for this provider."));
                continue;
            }
            var policy = DataPolicy.Decide(dataClass, consent, provider.IsLocal);
            if (!policy.Allowed)
            {
                exclusions.Add(new(providerName, ExclusionReason.Policy, policy.Reason));
                continue;
            }

            var suitable = models
                .Where(m => string.Equals(m.Provider, providerName, StringComparison.OrdinalIgnoreCase))
                .Where(m => m.Status is ModelStatus.Active or ModelStatus.Degraded)
                .Where(m => !provider.FreeModelsOnly || m.FreeTierEligible)
                .Where(m => Meets(m, requirement))
                .OrderBy(m => m.Status == ModelStatus.Active ? 0 : 1)
                .ThenBy(m => m.Priority)
                .ThenBy(m => m.ModelId, StringComparer.Ordinal)
                .ToList();
            if (suitable.Count == 0)
            {
                exclusions.Add(new(providerName, ExclusionReason.NoSuitableModel, "No active model meets the task's needs" + (provider.FreeModelsOnly ? " among free-tier models." : ".")));
                continue;
            }
            foreach (var model in suitable)
            {
                if (health.Unavailable(adapter.Name, model) is { } reason)
                {
                    exclusions.Add(new(providerName, reason, $"{model.ModelId} is being left alone for now."));
                    skipped = true;
                    continue;
                }
                candidates.Add(new(adapter.Name, model.ModelId, adapter, model, skipped));
            }
        }

        return new RoutePlan(candidates, exclusions);
    }

    internal static bool Meets(ModelRecord model, TaskRequirement requirement) => requirement.Kind switch
    {
        TaskKind.Embedding => model.EmbeddingDimension == requirement.EmbeddingDimension,
        TaskKind.Chat => model.EmbeddingDimension is null
            && model.ContextWindow >= requirement.MinContextWindow
            && (!requirement.StructuredOutput || model.StructuredOutput != StructuredOutputSupport.None),
        _ => false,
    };
}
