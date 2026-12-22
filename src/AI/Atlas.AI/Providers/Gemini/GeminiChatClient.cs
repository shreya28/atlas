using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Atlas.AI.Contracts;
using Atlas.AI.Gateway;
using Microsoft.Extensions.AI;

namespace Atlas.AI.Providers.Gemini;

/// <summary>One model on the Gemini API as an <see cref="IChatClient"/>. Never logs or echoes prompts, answers or the key.</summary>
internal sealed class GeminiChatClient(HttpClient http, Func<(Uri Endpoint, string? ApiKey)> settings, string modelId) : IChatClient
{
    internal const int MaxErrorBodyBytes = 64 * 1024;

    public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        var (endpoint, apiKey) = settings();
        if (string.IsNullOrWhiteSpace(apiKey))
            throw new AiProviderException(AiErrorCategory.Auth, "Gemini has no API key configured.");

        var model = options?.ModelId ?? modelId;
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(endpoint, $"v1beta/models/{Uri.EscapeDataString(model)}:generateContent"))
        {
            Content = new StringContent(BuildRequest(messages, options).ToJsonString(), Encoding.UTF8, "application/json"),
        };
        // Header, not the query string: query strings end up in proxy and server logs.
        request.Headers.TryAddWithoutValidation("x-goog-api-key", apiKey);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            throw new AiProviderException(AiErrorCategory.Transient, "Could not reach Gemini.", null, ex);
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                var body = await ReadLimitedAsync(response.Content, cancellationToken).ConfigureAwait(false);
                throw GeminiErrors.Map(response.StatusCode, body, response.Headers.RetryAfter);
            }

            JsonDocument json;
            try
            {
                var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                await using (stream.ConfigureAwait(false))
                {
                    json = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
                }
            }
            catch (JsonException ex)
            {
                throw new AiProviderException(AiErrorCategory.MalformedOutput, "Gemini returned a body that is not JSON.", null, ex);
            }

            using (json)
            {
                return ParseResponse(json.RootElement, model);
            }
        }
    }

    internal static JsonObject BuildRequest(IEnumerable<ChatMessage> messages, ChatOptions? options)
    {
        var system = new StringBuilder();
        var contents = new JsonArray();
        foreach (var message in messages)
        {
            if (message.Role == ChatRole.System)
            {
                if (system.Length > 0) system.Append("\n\n");
                system.Append(message.Text);
                continue;
            }
            var role = message.Role == ChatRole.Assistant ? "model" : "user";
            contents.Add(new JsonObject { ["role"] = role, ["parts"] = new JsonArray(new JsonObject { ["text"] = message.Text }) });
        }

        var body = new JsonObject { ["contents"] = contents };
        if (system.Length > 0)
            body["systemInstruction"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = system.ToString() }) };

        var config = new JsonObject();
        if (options?.MaxOutputTokens is { } max) config["maxOutputTokens"] = max;
        // Sent only when a caller asks: some newer Gemini models no longer accept temperature.
        if (options?.Temperature is { } temperature) config["temperature"] = temperature;
        if (options?.ResponseFormat is ChatResponseFormatJson json)
        {
            config["responseMimeType"] = "application/json";
            if (json.Schema is { } schema) config["responseJsonSchema"] = CleanSchema(schema);
        }
        if (config.Count > 0) body["generationConfig"] = config;
        return body;
    }

    /// <summary>Gemini accepts a subset of JSON Schema; the meta-schema marker is not part of it.</summary>
    internal static JsonNode CleanSchema(JsonElement schema)
    {
        var node = JsonNode.Parse(schema.GetRawText())!;
        if (node is JsonObject obj) obj.Remove("$schema");
        return node;
    }

    internal static ChatResponse ParseResponse(JsonElement root, string requestedModel)
    {
        if (root.TryGetProperty("promptFeedback", out var feedback) && feedback.TryGetProperty("blockReason", out var blockReason)
            && blockReason.ValueKind == JsonValueKind.String)
            throw new AiProviderException(AiErrorCategory.ContentFiltered, "Gemini blocked the request.");

        if (!root.TryGetProperty("candidates", out var candidates) || candidates.ValueKind != JsonValueKind.Array || candidates.GetArrayLength() == 0)
            throw new AiProviderException(AiErrorCategory.MalformedOutput, "Gemini returned no answer.");

        var candidate = candidates[0];
        var finish = candidate.TryGetProperty("finishReason", out var f) && f.ValueKind == JsonValueKind.String ? f.GetString() : null;
        var text = new StringBuilder();
        if (candidate.TryGetProperty("content", out var content) && content.TryGetProperty("parts", out var parts) && parts.ValueKind == JsonValueKind.Array)
        {
            foreach (var part in parts.EnumerateArray())
            {
                // Thought summaries are the model's reasoning, never the answer.
                if (part.TryGetProperty("thought", out var thought) && thought.ValueKind == JsonValueKind.True) continue;
                if (part.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String) text.Append(t.GetString());
            }
        }

        var reason = finish switch
        {
            null or "STOP" or "FINISH_REASON_UNSPECIFIED" => ChatFinishReason.Stop,
            "MAX_TOKENS" => ChatFinishReason.Length,
            "SAFETY" or "PROHIBITED_CONTENT" or "BLOCKLIST" or "SPII" or "RECITATION" or "IMAGE_SAFETY" or "IMAGE_PROHIBITED_CONTENT" => ChatFinishReason.ContentFilter,
            "MALFORMED_RESPONSE" or "MALFORMED_FUNCTION_CALL" => throw new AiProviderException(AiErrorCategory.MalformedOutput, "Gemini produced a malformed answer."),
            _ => ChatFinishReason.Stop,
        };

        var response = new ChatResponse(new ChatMessage(ChatRole.Assistant, text.ToString()))
        {
            FinishReason = reason,
            ModelId = root.TryGetProperty("modelVersion", out var mv) && mv.ValueKind == JsonValueKind.String ? mv.GetString() : requestedModel,
            ResponseId = root.TryGetProperty("responseId", out var id) && id.ValueKind == JsonValueKind.String ? id.GetString() : null,
        };
        if (root.TryGetProperty("usageMetadata", out var usage))
        {
            long? Count(string name) => usage.TryGetProperty(name, out var v) && v.TryGetInt64(out var n) ? n : null;
            var thoughts = Count("thoughtsTokenCount");
            var candidatesTokens = Count("candidatesTokenCount");
            response.Usage = new UsageDetails
            {
                InputTokenCount = Count("promptTokenCount"),
                // Thinking tokens are billed and count against the free quota, so they are part of the output here.
                OutputTokenCount = candidatesTokens is null && thoughts is null ? null : (candidatesTokens ?? 0) + (thoughts ?? 0),
                TotalTokenCount = Count("totalTokenCount"),
            };
        }
        return response;
    }

    private static async Task<string> ReadLimitedAsync(HttpContent content, CancellationToken cancellationToken)
    {
        var stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            var buffer = new byte[MaxErrorBodyBytes];
            var total = 0;
            int read;
            while (total < buffer.Length && (read = await stream.ReadAsync(buffer.AsMemory(total), cancellationToken).ConfigureAwait(false)) > 0)
                total += read;
            return Encoding.UTF8.GetString(buffer, 0, total);
        }
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Streaming arrives with the planner UI (M6).");

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is null && serviceType == typeof(ChatClientMetadata) ? new ChatClientMetadata(GeminiProvider.ProviderName, null, modelId)
        : serviceKey is null && serviceType.IsInstanceOfType(this) ? this
        : null;

    public void Dispose()
    {
        // The HttpClient belongs to GeminiProvider.
    }
}
