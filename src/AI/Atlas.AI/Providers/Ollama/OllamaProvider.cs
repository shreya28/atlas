using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Atlas.AI.Configuration;
using Atlas.AI.Contracts;
using Atlas.AI.Gateway;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace Atlas.AI.Providers.Ollama;

/// <summary>
/// The local model adapter (AI-M4), over Ollama's native <c>/api/chat</c> and <c>/api/embed</c>. This is the only
/// provider that may see private data without consent, so it makes sure the data stays put: Ollama can also serve
/// cloud models through the same local address, and those are refused at start-up by name and again before every
/// request by asking the server; redirects and system proxies are off. Decisions are recorded in
/// docs/IMPLEMENTATION_STATUS.md, "AI-M4 verification log".
/// </summary>
internal sealed class OllamaProvider : IAiProvider, IDisposable
{
    public const string ProviderName = "Ollama";

    /// <summary>Used when a model is not listed in Ai:Models. Ollama's own default can be as small as 4,096.</summary>
    internal const int DefaultContextWindow = 8_192;

    /// <summary>127.0.0.1, not localhost: on Windows localhost tries IPv6 first, which adds about two seconds to every call.</summary>
    internal static readonly Uri DefaultEndpoint = new("http://127.0.0.1:11434/");

    private readonly IOptionsMonitor<AiOptions> options;
    private readonly HttpClient http;

    public OllamaProvider(IOptionsMonitor<AiOptions> options)
        : this(options, ProviderHttp.CreateHandler(useProxy: false))
    {
    }

    internal OllamaProvider(IOptionsMonitor<AiOptions> options, HttpMessageHandler handler)
    {
        this.options = options;
        // The gateway owns timeouts; this is a backstop above the longest one it allows.
        http = new HttpClient(handler, disposeHandler: true) { Timeout = TimeSpan.FromMinutes(6) };
    }

    public string Name => ProviderName;

    public IChatClient GetChatClient(string modelId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelId);
        return new OllamaChatClient(this, modelId);
    }

    public IEmbeddingGenerator<string, Embedding<float>> GetEmbeddingGenerator(string modelId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelId);
        return new OllamaEmbeddingGenerator(this, modelId);
    }

    /// <summary>Cloud models are tagged <c>:cloud</c> or, with a size, <c>:120b-cloud</c>.</summary>
    public static bool IsCloudName(string modelId) =>
        modelId.EndsWith(":cloud", StringComparison.OrdinalIgnoreCase) || modelId.EndsWith("-cloud", StringComparison.OrdinalIgnoreCase);

    /// <summary>The window Atlas runs a model with: its Ai:Models entry, which may be smaller than the model's maximum to save memory.</summary>
    internal int ContextWindow(string modelId)
    {
        var configured = options.CurrentValue.Models
            .FirstOrDefault(m => string.Equals(m.Provider, ProviderName, StringComparison.OrdinalIgnoreCase) && m.ModelId == modelId)?.ContextWindow ?? 0;
        return configured > 0 ? configured : DefaultContextWindow;
    }

    /// <summary>
    /// Refuses a model that would run on someone else's machine. The name alone is not enough: a cloud model can be
    /// copied to any local name, but the server still reports where it really runs.
    /// </summary>
    internal async Task EnsureLocalAsync(string modelId, CancellationToken cancellationToken)
    {
        if (IsCloudName(modelId)) throw CloudRefused();
        using var details = await PostAsync("api/show", new JsonObject { ["model"] = modelId }, cancellationToken).ConfigureAwait(false);
        if (IsRemote(details.RootElement)) throw CloudRefused();
    }

    internal static bool IsRemote(JsonElement root) => HasText(root, "remote_host") || HasText(root, "remote_model");

    private static bool HasText(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(value.GetString());

    private static AiProviderException CloudRefused() =>
        new(AiErrorCategory.Auth, "Ollama would run this model in its cloud, and Atlas uses Ollama for local models only.");

    internal async Task<JsonDocument> PostAsync(string path, JsonObject body, CancellationToken cancellationToken)
    {
        var endpoint = options.CurrentValue.Providers.GetValueOrDefault(ProviderName)?.Endpoint ?? DefaultEndpoint;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(endpoint, path))
            {
                Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
            };
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) throw OllamaErrors.Map((int)response.StatusCode);

            var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            await using (stream.ConfigureAwait(false))
            {
                var json = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
                if (json.RootElement.ValueKind == JsonValueKind.Object && !json.RootElement.TryGetProperty("error", out _)) return json;
                var failed = json.RootElement.ValueKind == JsonValueKind.Object;
                json.Dispose();
                throw failed
                    ? new AiProviderException(AiErrorCategory.Transient, "Ollama failed while answering.")
                    : new AiProviderException(AiErrorCategory.MalformedOutput, "Ollama returned an unexpected body.");
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            throw new AiProviderException(AiErrorCategory.Transient, "Could not reach Ollama. Is it running?", null, ex);
        }
        catch (JsonException ex)
        {
            throw new AiProviderException(AiErrorCategory.MalformedOutput, "Ollama returned a body that is not JSON.", null, ex);
        }
    }

    public void Dispose() => http.Dispose();
}

/// <summary>
/// Sorts Ollama errors into the gateway taxonomy (docs.ollama.com/api/errors, read 2026-12-23). Only the status is
/// kept: Ollama's text can quote the request.
/// </summary>
internal static class OllamaErrors
{
    public static AiProviderException Map(int status)
    {
        var (category, what) = status switch
        {
            // Cloud sign-in, payment or "cloud disabled": a local model never answers these.
            401 or 402 or 403 => (AiErrorCategory.Auth, "the server refused the request"),
            // Not pulled on this machine: another model or provider may still answer.
            404 => (AiErrorCategory.Transient, "the model is not installed"),
            429 => (AiErrorCategory.RateLimited, "rate limited"),
            // 500 covers a model that does not fit in memory; 503 a full request queue.
            408 or >= 500 => (AiErrorCategory.Transient, "the server could not run the model"),
            // Redirects are never followed, so private text cannot be sent on to another host.
            >= 300 and < 400 => (AiErrorCategory.Auth, "the server tried to redirect"),
            // Includes 400 when the text is longer than the context window.
            _ => (AiErrorCategory.InvalidRequest, "the request was rejected"),
        };
        return new(category, string.Create(System.Globalization.CultureInfo.InvariantCulture, $"Ollama {status}: {what}."));
    }
}
