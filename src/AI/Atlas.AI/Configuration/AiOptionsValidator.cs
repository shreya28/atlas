using Microsoft.Extensions.Options;

namespace Atlas.AI.Configuration;

/// <summary>
/// Checks the "Ai" section at start-up. Mistakes that could send data to the wrong place, or spend money, stop
/// the app with a clear message. A missing key does not: that provider is simply unavailable.
/// </summary>
internal sealed class AiOptionsValidator : IValidateOptions<AiOptions>
{
    public ValidateOptionsResult Validate(string? name, AiOptions options)
    {
        var errors = new List<string>();

        foreach (var (provider, p) in options.Providers)
        {
            if (p.IsLocal && p.Endpoint is null)
                errors.Add($"Ai:Providers:{provider} is local but has no Endpoint.");
            if (p.IsLocal && !string.IsNullOrEmpty(p.ApiKey))
                errors.Add($"Ai:Providers:{provider} is marked local but has an ApiKey; local providers need none. Check that it really runs on infrastructure Atlas controls.");
            if (p.IsLocal && p.RequiresBudget)
                errors.Add($"Ai:Providers:{provider} cannot be both local and paid.");
            if (p.ChatTimeoutSeconds is < 1 or > 300)
                errors.Add($"Ai:Providers:{provider}:ChatTimeoutSeconds must be between 1 and 300.");
            if (p.EmbeddingTimeoutSeconds is < 1 or > 120)
                errors.Add($"Ai:Providers:{provider}:EmbeddingTimeoutSeconds must be between 1 and 120.");
            if (p.RequestsPerMinute is < 1 || p.RequestsPerDay is < 1)
                errors.Add($"Ai:Providers:{provider}: RequestsPerMinute and RequestsPerDay must be at least 1 when set.");
            if (string.Equals(provider, Atlas.AI.Providers.Grok.GrokProvider.ProviderName, StringComparison.OrdinalIgnoreCase) && !p.RequiresBudget)
                errors.Add($"Ai:Providers:{provider} costs money, so RequiresBudget must stay true.");
            if (p.MonthlyBudgetUsd < 0)
                errors.Add($"Ai:Providers:{provider}:MonthlyBudgetUsd cannot be negative.");
            if (p.Endpoint is { } endpoint && endpoint.Scheme is not ("http" or "https"))
                errors.Add($"Ai:Providers:{provider}:Endpoint must be an http or https address.");
            if (p.Endpoint is { } remote && !p.IsLocal && remote.Scheme != "https")
                errors.Add($"Ai:Providers:{provider}:Endpoint must use https for a cloud provider.");
        }

        foreach (var (task, providers) in options.Routing)
        {
            if (!AiTaskCatalog.All.ContainsKey(task))
                errors.Add($"Ai:Routing:{task} is not a known task ({string.Join(", ", AiTaskCatalog.All.Keys)}).");
            foreach (var provider in providers.Where(p => !options.Providers.ContainsKey(p)))
                errors.Add($"Ai:Routing:{task} names {provider}, which is not under Ai:Providers.");
            foreach (var duplicate in providers.GroupBy(p => p, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
                errors.Add($"Ai:Routing:{task} lists {duplicate.Key} more than once.");
        }

        foreach (var model in options.Models)
        {
            var where = $"Ai:Models ({model.Provider}/{model.ModelId})";
            if (string.IsNullOrWhiteSpace(model.Provider) || string.IsNullOrWhiteSpace(model.ModelId))
                errors.Add("Ai:Models has an entry without Provider or ModelId.");
            else if (!options.Providers.ContainsKey(model.Provider))
                errors.Add($"{where}: provider is not under Ai:Providers.");
            if (model.ModelId.Length > 200)
                errors.Add($"{where}: ModelId is longer than 200 characters.");
            if (model.ContextWindow < 0)
                errors.Add($"{where}: ContextWindow cannot be negative.");
            if (model.RequestsPerMinute is < 1 || model.RequestsPerDay is < 1)
                errors.Add($"{where}: RequestsPerMinute and RequestsPerDay must be at least 1 when set.");
            if (model.EmbeddingDimension is <= 0)
                errors.Add($"{where}: EmbeddingDimension must be positive when set.");
            if (options.Providers.TryGetValue(model.Provider, out var paid) && paid.RequiresBudget)
            {
                if (model.FreeTierEligible)
                    errors.Add($"{where}: is marked free, but its provider charges for every call.");
                if (model.InputUsdPerMillion is not > 0 || model.OutputUsdPerMillion is not > 0)
                    errors.Add($"{where}: needs InputUsdPerMillion and OutputUsdPerMillion, so that its cost can be limited.");
            }
            // Ollama serves its cloud models through the same local address, so "local" private data would leave the machine.
            if (string.Equals(model.Provider, Atlas.AI.Providers.Ollama.OllamaProvider.ProviderName, StringComparison.OrdinalIgnoreCase)
                && Atlas.AI.Providers.Ollama.OllamaProvider.IsCloudName(model.ModelId))
                errors.Add($"{where}: is an Ollama cloud model, which would send local-only data off this machine.");
            // OpenRouter marks free variants with a :free suffix; the same model without it is billed.
            if (string.Equals(model.Provider, Atlas.AI.Providers.OpenRouter.OpenRouterProvider.ProviderName, StringComparison.OrdinalIgnoreCase)
                && model.FreeTierEligible && !Atlas.AI.Providers.OpenRouter.OpenRouterProvider.IsFreeModel(model.ModelId))
                errors.Add($"{where}: is marked free, but OpenRouter free models end in :free; without it the model is billed.");
        }
        foreach (var duplicate in options.Models.GroupBy(m => (m.Provider.ToUpperInvariant(), m.ModelId)).Where(g => g.Count() > 1))
            errors.Add($"Ai:Models lists {duplicate.First().Provider}/{duplicate.First().ModelId} more than once.");

        if (options.Timeouts.ChatSeconds is < 1 or > 300)
            errors.Add("Ai:Timeouts:ChatSeconds must be between 1 and 300.");
        if (options.Timeouts.OverallSeconds is < 1 or > 600)
            errors.Add("Ai:Timeouts:OverallSeconds must be between 1 and 600.");
        if (options.Timeouts.EmbeddingSeconds is < 1 or > 120)
            errors.Add("Ai:Timeouts:EmbeddingSeconds must be between 1 and 120.");

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}
