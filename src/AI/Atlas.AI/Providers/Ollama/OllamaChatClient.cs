using System.Text.Json;
using System.Text.Json.Nodes;
using Atlas.AI.Contracts;
using Atlas.AI.Gateway;
using Microsoft.Extensions.AI;

namespace Atlas.AI.Providers.Ollama;

/// <summary>One local model as an <see cref="IChatClient"/>. Never logs or echoes prompts or answers.</summary>
internal sealed class OllamaChatClient(OllamaProvider provider, string modelId) : IChatClient
{
    public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        var model = options?.ModelId ?? modelId;
        await provider.EnsureLocalAsync(model, cancellationToken).ConfigureAwait(false);
        using var json = await provider.PostAsync("api/chat", BuildRequest(model, provider.ContextWindow(model), messages, options), cancellationToken).ConfigureAwait(false);
        return ParseResponse(json.RootElement, model);
    }

    internal static JsonObject BuildRequest(string model, int contextWindow, IEnumerable<ChatMessage> messages, ChatOptions? options)
    {
        var list = new JsonArray();
        foreach (var message in messages)
        {
            var role = message.Role == ChatRole.System ? "system" : message.Role == ChatRole.Assistant ? "assistant" : "user";
            list.Add(new JsonObject { ["role"] = role, ["content"] = message.Text });
        }

        // num_ctx is always explicit: Ollama's default depends on the machine. truncate and shift off: a prompt that
        // does not fit must fail, not lose its oldest messages without anyone noticing.
        var settings = new JsonObject { ["num_ctx"] = contextWindow };
        if (options?.MaxOutputTokens is { } max) settings["num_predict"] = max;
        if (options?.Temperature is { } temperature) settings["temperature"] = temperature;
        var body = new JsonObject
        {
            ["model"] = model,
            ["messages"] = list,
            ["stream"] = false,
            ["truncate"] = false,
            ["shift"] = false,
            ["options"] = settings,
        };
        if (options?.ResponseFormat is ChatResponseFormatJson json)
            body["format"] = json.Schema is { } schema ? JsonNode.Parse(schema.GetRawText()) : JsonValue.Create("json");
        return body;
    }

    internal static ChatResponse ParseResponse(JsonElement root, string requestedModel)
    {
        if (!root.TryGetProperty("done", out var done) || done.ValueKind != JsonValueKind.True
            || !root.TryGetProperty("message", out var message) || message.ValueKind != JsonValueKind.Object)
            throw new AiProviderException(AiErrorCategory.MalformedOutput, "Ollama returned an incomplete answer.");

        // message.thinking is the model's reasoning, never the answer.
        var text = message.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.String ? content.GetString() : null;
        var cut = root.TryGetProperty("done_reason", out var reason) && reason.ValueKind == JsonValueKind.String && reason.GetString() == "length";
        long? Count(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? n : null;
        var (input, output) = (Count("prompt_eval_count"), Count("eval_count"));
        return new ChatResponse(new ChatMessage(ChatRole.Assistant, text ?? ""))
        {
            FinishReason = cut ? ChatFinishReason.Length : ChatFinishReason.Stop,
            ModelId = requestedModel,
            Usage = new UsageDetails { InputTokenCount = input, OutputTokenCount = output, TotalTokenCount = input + output },
        };
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Streaming arrives with the planner UI (M6).");

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is null && serviceType == typeof(ChatClientMetadata) ? new ChatClientMetadata(OllamaProvider.ProviderName, null, modelId)
        : serviceKey is null && serviceType.IsInstanceOfType(this) ? this
        : null;

    public void Dispose()
    {
        // The HttpClient belongs to OllamaProvider.
    }
}
