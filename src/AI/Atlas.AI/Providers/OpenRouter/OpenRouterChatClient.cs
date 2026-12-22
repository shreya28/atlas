using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Atlas.AI.Contracts;
using Atlas.AI.Gateway;
using Microsoft.Extensions.AI;

namespace Atlas.AI.Providers.OpenRouter;

/// <summary>One OpenRouter model as an <see cref="IChatClient"/>. Never logs or echoes prompts, answers or the key.</summary>
internal sealed class OpenRouterChatClient(HttpClient http, Func<OpenRouterSettings> settings, string modelId) : IChatClient
{
    /// <summary>The per-answer cost OpenRouter reports, in US dollars; free models report 0.</summary>
    public const string CostProperty = "openrouter.cost";

    public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        var current = settings();
        if (string.IsNullOrWhiteSpace(current.ApiKey))
            throw new AiProviderException(AiErrorCategory.Auth, "OpenRouter has no API key configured.");

        var model = options?.ModelId ?? modelId;
        if (current.FreeModelsOnly && !OpenRouterProvider.IsFreeModel(model))
            throw new AiProviderException(AiErrorCategory.InvalidRequest,
                string.Create(CultureInfo.InvariantCulture, $"OpenRouter model {model} is not a free (:free) model, and only free models are allowed."));

        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(current.Endpoint, "v1/chat/completions"))
        {
            Content = new StringContent(BuildRequest(model, messages, options).ToJsonString(), Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", current.ApiKey);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        // No HTTP-Referer: OpenRouter creates a public app listing for the first new referer it sees.

        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            throw new AiProviderException(AiErrorCategory.Transient, "Could not reach OpenRouter.", null, ex);
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                var body = await ProviderHttp.ReadLimitedAsync(response.Content, cancellationToken).ConfigureAwait(false);
                throw OpenRouterErrors.Map((int)response.StatusCode, body, response.Headers, DateTimeOffset.UtcNow);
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
                throw new AiProviderException(AiErrorCategory.MalformedOutput, "OpenRouter returned a body that is not JSON.", null, ex);
            }

            using (json)
            {
                return ParseResponse(json.RootElement, model, response.Headers);
            }
        }
    }

    internal static JsonObject BuildRequest(string model, IEnumerable<ChatMessage> messages, ChatOptions? options)
    {
        var list = new JsonArray();
        foreach (var message in messages)
        {
            var role = message.Role == ChatRole.System ? "system" : message.Role == ChatRole.Assistant ? "assistant" : "user";
            list.Add(new JsonObject { ["role"] = role, ["content"] = message.Text });
        }

        // Routing limits on every request. max_price 0: only endpoints that charge nothing may serve it, a second
        // guard behind the :free check. data_collection deny: skip providers that store or train on prompts.
        var provider = new JsonObject
        {
            ["max_price"] = new JsonObject { ["prompt"] = 0, ["completion"] = 0, ["request"] = 0 },
            ["data_collection"] = "deny",
        };

        var body = new JsonObject { ["model"] = model, ["messages"] = list, ["stream"] = false, ["provider"] = provider };
        if (options?.MaxOutputTokens is { } max) body["max_tokens"] = max;
        if (options?.Temperature is { } temperature) body["temperature"] = temperature;
        if (options?.ResponseFormat is ChatResponseFormatJson json)
        {
            body["response_format"] = json.Schema is { } schema
                ? new JsonObject
                {
                    ["type"] = "json_schema",
                    ["json_schema"] = new JsonObject
                    {
                        ["name"] = SchemaName(json.SchemaName),
                        ["strict"] = true,
                        ["schema"] = CleanSchema(schema),
                    },
                }
                : new JsonObject { ["type"] = "json_object" };
            // Without this, a provider that cannot honour response_format would silently ignore it.
            provider["require_parameters"] = true;
        }
        return body;
    }

    /// <summary>OpenAI-style schema names allow letters, digits, underscores and dashes, up to 64 characters.</summary>
    internal static string SchemaName(string? name)
    {
        var clean = new string((name ?? "").Where(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-').ToArray());
        return clean.Length == 0 ? "result" : clean[..Math.Min(clean.Length, 64)];
    }

    internal static JsonNode CleanSchema(JsonElement schema)
    {
        var node = JsonNode.Parse(schema.GetRawText())!;
        if (node is JsonObject obj) obj.Remove("$schema");
        return node;
    }

    internal static ChatResponse ParseResponse(JsonElement root, string requestedModel, HttpResponseHeaders? headers = null)
    {
        // A 200 can carry an error instead of an answer.
        if (root.TryGetProperty("error", out var topError) && topError.ValueKind == JsonValueKind.Object)
            throw OpenRouterErrors.FromBodyError(topError, headers);

        if (!root.TryGetProperty("choices", out var choices) || choices.ValueKind != JsonValueKind.Array || choices.GetArrayLength() == 0)
            throw new AiProviderException(AiErrorCategory.MalformedOutput, "OpenRouter returned no answer.");

        var choice = choices[0];
        if (choice.TryGetProperty("error", out var choiceError) && choiceError.ValueKind == JsonValueKind.Object)
            throw OpenRouterErrors.FromBodyError(choiceError, headers);

        var finish = choice.TryGetProperty("finish_reason", out var f) && f.ValueKind == JsonValueKind.String ? f.GetString() : null;
        var text = choice.TryGetProperty("message", out var message) && message.TryGetProperty("content", out var content)
            && content.ValueKind == JsonValueKind.String ? content.GetString() ?? "" : "";

        var reason = finish switch
        {
            "length" => ChatFinishReason.Length,
            "content_filter" => ChatFinishReason.ContentFilter,
            "tool_calls" => ChatFinishReason.ToolCalls,
            "error" => throw new AiProviderException(AiErrorCategory.Transient, "OpenRouter's provider failed while answering."),
            _ => ChatFinishReason.Stop,
        };
        if (reason == ChatFinishReason.Stop && text.Length == 0)
            throw new AiProviderException(AiErrorCategory.MalformedOutput, "OpenRouter returned an empty answer.");

        var response = new ChatResponse(new ChatMessage(ChatRole.Assistant, text))
        {
            FinishReason = reason,
            ModelId = root.TryGetProperty("model", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() : requestedModel,
            ResponseId = root.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String ? id.GetString() : null,
        };
        if (root.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object)
        {
            long? Count(string name) => usage.TryGetProperty(name, out var v) && v.TryGetInt64(out var n) ? n : null;
            response.Usage = new UsageDetails
            {
                InputTokenCount = Count("prompt_tokens"),
                OutputTokenCount = Count("completion_tokens"),
                TotalTokenCount = Count("total_tokens"),
            };
            if (usage.TryGetProperty("cost", out var cost) && cost.TryGetDecimal(out var dollars))
                (response.AdditionalProperties ??= [])[CostProperty] = dollars;
        }
        return response;
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Streaming arrives with the planner UI (M6).");

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is null && serviceType == typeof(ChatClientMetadata) ? new ChatClientMetadata(OpenRouterProvider.ProviderName, null, modelId)
        : serviceKey is null && serviceType.IsInstanceOfType(this) ? this
        : null;

    public void Dispose()
    {
        // The HttpClient belongs to OpenRouterProvider.
    }
}
