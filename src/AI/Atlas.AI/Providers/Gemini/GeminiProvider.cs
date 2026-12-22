using Atlas.AI.Configuration;
using Atlas.AI.Gateway;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace Atlas.AI.Providers.Gemini;

/// <summary>
/// The Gemini Developer API adapter (AI-M2), over REST <c>v1beta/models/{model}:generateContent</c>.
/// Decisions (docs/AI_ARCHITECTURE.md §2): our own small REST client rather than the Google.GenAI SDK, so every
/// error maps exactly onto the gateway's taxonomy; generateContent rather than the newer Interactions API, which
/// Google still fully supports and whose .NET support is in preview; no Gemini embeddings (Atlas embeds locally,
/// and vectors from different models cannot be mixed).
/// </summary>
internal sealed class GeminiProvider : IAiProvider, IDisposable
{
    public const string ProviderName = "Gemini";
    internal static readonly Uri DefaultEndpoint = new("https://generativelanguage.googleapis.com/");

    private readonly IOptionsMonitor<AiOptions> options;
    private readonly HttpClient http;

    public GeminiProvider(IOptionsMonitor<AiOptions> options)
        : this(options, new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
    {
    }

    /// <summary>
    /// The client is built here, not through IHttpClientFactory: the app-wide default HTTP pipeline retries 429
    /// and 5xx responses, which would silently resend AI requests and spend free quota. Retries belong to the
    /// gateway (AI-M6). The gateway also owns timeouts; this limit is only a backstop.
    /// </summary>
    internal GeminiProvider(IOptionsMonitor<AiOptions> options, HttpMessageHandler handler)
    {
        this.options = options;
        http = new HttpClient(handler, disposeHandler: true) { Timeout = TimeSpan.FromMinutes(3) };
    }

    public string Name => ProviderName;

    public IChatClient GetChatClient(string modelId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelId);
        return new GeminiChatClient(http, Settings, modelId);
    }

    public IEmbeddingGenerator<string, Embedding<float>> GetEmbeddingGenerator(string modelId) =>
        throw new NotSupportedException("Atlas does not use Gemini embeddings; the embed task runs on the local model.");

    /// <summary>Read on every call, so a rotated key or endpoint takes effect without a restart.</summary>
    private (Uri Endpoint, string? ApiKey) Settings()
    {
        var provider = options.CurrentValue.Providers.GetValueOrDefault(ProviderName);
        return (provider?.Endpoint ?? DefaultEndpoint, provider?.ApiKey);
    }

    public void Dispose() => http.Dispose();
}
