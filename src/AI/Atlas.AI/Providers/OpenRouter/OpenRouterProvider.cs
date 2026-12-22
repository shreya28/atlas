using Atlas.AI.Configuration;
using Atlas.AI.Gateway;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace Atlas.AI.Providers.OpenRouter;

/// <summary>
/// The OpenRouter adapter (AI-M3), over the OpenAI-style <c>api/v1/chat/completions</c> endpoint, limited to free
/// (<c>:free</c>) models. Paid use is blocked three times over: the start-up check refuses an OpenRouter model
/// marked free whose id does not end in <c>:free</c>; this adapter refuses to send any other model id while
/// FreeModelsOnly is on; and every request carries a zero price ceiling, so OpenRouter may route it only to
/// endpoints that charge nothing. Decisions are recorded in docs/IMPLEMENTATION_STATUS.md, "AI-M3 verification log".
/// </summary>
internal sealed class OpenRouterProvider : IAiProvider, IDisposable
{
    public const string ProviderName = "OpenRouter";
    public const string FreeSuffix = ":free";
    internal static readonly Uri DefaultEndpoint = new("https://openrouter.ai/api/");

    private readonly IOptionsMonitor<AiOptions> options;
    private readonly HttpClient http;

    public OpenRouterProvider(IOptionsMonitor<AiOptions> options)
        : this(options, new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
    {
    }

    /// <summary>Own client without the app-wide retry handler, for the same reason as the Gemini adapter: no silent resends.</summary>
    internal OpenRouterProvider(IOptionsMonitor<AiOptions> options, HttpMessageHandler handler)
    {
        this.options = options;
        http = new HttpClient(handler, disposeHandler: true) { Timeout = TimeSpan.FromMinutes(3) };
    }

    public string Name => ProviderName;

    public IChatClient GetChatClient(string modelId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelId);
        return new OpenRouterChatClient(http, Settings, modelId);
    }

    public IEmbeddingGenerator<string, Embedding<float>> GetEmbeddingGenerator(string modelId) =>
        throw new NotSupportedException("Atlas does not use OpenRouter embeddings; the embed task runs on the local model.");

    public static bool IsFreeModel(string modelId) => modelId.EndsWith(FreeSuffix, StringComparison.Ordinal);

    /// <summary>Read on every call, so a rotated key takes effect without a restart.</summary>
    private OpenRouterSettings Settings()
    {
        var provider = options.CurrentValue.Providers.GetValueOrDefault(ProviderName);
        return new(provider?.Endpoint ?? DefaultEndpoint, provider?.ApiKey, provider?.FreeModelsOnly ?? true);
    }

    public void Dispose() => http.Dispose();
}

internal sealed record OpenRouterSettings(Uri Endpoint, string? ApiKey, bool FreeModelsOnly);
