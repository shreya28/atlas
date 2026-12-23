using Atlas.AI.Configuration;
using Atlas.AI.Gateway;
using Atlas.AI.Spending;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Atlas.AI.Providers.Grok;

/// <summary>
/// The Grok adapter (AI-M5), over xAI's Responses endpoint. It costs money, so it ships switched off, and every
/// call must first fit in Ai:Providers:Grok:MonthlyBudgetUsd. xAI documents no free allowance, so a confirmed
/// allowance alone does not open it: give it a budget of that size. Decisions are recorded in
/// docs/IMPLEMENTATION_STATUS.md, "AI-M5 verification log".
/// </summary>
internal sealed class GrokProvider : IAiProvider, IDisposable
{
    public const string ProviderName = "Grok";
    internal static readonly Uri DefaultEndpoint = new("https://api.grok.com/");

    private readonly IOptionsMonitor<AiOptions> options;
    private readonly ISpendLedger ledger;
    private readonly ILogger<GrokProvider> logger;
    private readonly HttpClient http;

    public GrokProvider(IOptionsMonitor<AiOptions> options, ISpendLedger ledger, ILogger<GrokProvider> logger)
        : this(options, ledger, logger, ProviderHttp.CreateHandler())
    {
    }

    /// <summary>Own client without the app-wide retry handler: a silent resend would be paid for twice.</summary>
    internal GrokProvider(IOptionsMonitor<AiOptions> options, ISpendLedger ledger, ILogger<GrokProvider> logger, HttpMessageHandler handler)
    {
        this.options = options;
        this.ledger = ledger;
        this.logger = logger;
        http = new HttpClient(handler, disposeHandler: true) { Timeout = TimeSpan.FromMinutes(3) };
    }

    public string Name => ProviderName;

    public IChatClient GetChatClient(string modelId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelId);
        return new GrokChatClient(http, Settings, ledger, logger, modelId);
    }

    public IEmbeddingGenerator<string, Embedding<float>> GetEmbeddingGenerator(string modelId) =>
        throw new NotSupportedException("Atlas does not use Grok embeddings; the embed task runs on the local model.");

    /// <summary>Read on every call, so a rotated key, a lower budget or switching it off takes effect at once.</summary>
    private GrokSettings Settings(string modelId)
    {
        var current = options.CurrentValue;
        var provider = current.Providers.GetValueOrDefault(ProviderName);
        var model = current.Models.FirstOrDefault(m => string.Equals(m.Provider, ProviderName, StringComparison.OrdinalIgnoreCase) && m.ModelId == modelId);
        return new(
            provider?.Endpoint ?? DefaultEndpoint, provider?.ApiKey, provider?.Enabled ?? false, provider?.MonthlyBudgetUsd ?? 0,
            model?.InputUsdPerMillion, model?.OutputUsdPerMillion);
    }

    public void Dispose() => http.Dispose();
}

/// <summary>A class, not a record, so the key can never end up in a generated ToString().</summary>
internal sealed class GrokSettings(Uri endpoint, string? apiKey, bool enabled, decimal monthlyBudgetUsd, decimal? inputUsdPerMillion, decimal? outputUsdPerMillion)
{
    public Uri Endpoint => endpoint;
    public string? ApiKey => apiKey;
    public bool Enabled => enabled;
    public decimal MonthlyBudgetUsd => monthlyBudgetUsd;
    public decimal? InputUsdPerMillion => inputUsdPerMillion;
    public decimal? OutputUsdPerMillion => outputUsdPerMillion;
}
