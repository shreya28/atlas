using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Atlas.AI.Contracts;
using Atlas.AI.Gateway;
using Atlas.AI.Spending;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace Atlas.AI.Providers.Grok;

/// <summary>
/// One Grok model as an <see cref="IChatClient"/>. Sets the worst-case cost aside before sending, and corrects it
/// to what xAI reports afterwards. Never logs or echoes prompts, answers or the key.
/// Shapes, prices and errors follow docs.grok.com (read 2026-12-23).
/// </summary>
internal sealed partial class GrokChatClient(HttpClient http, Func<string, GrokSettings> settings, ISpendLedger ledger, ILogger logger, string modelId) : IChatClient
{
    /// <summary>What the answer cost, in US dollars.</summary>
    public const string CostProperty = "grok.cost";

    internal const int DefaultMaxOutputTokens = 8_000;

    /// <summary>From this many prompt tokens, xAI charges double for the whole request.</summary>
    internal const int LongPromptTokens = 200_000;

    /// <summary>What xAI charges for a request it refuses under its usage guidelines.</summary>
    internal const decimal RefusalFeeUsd = 0.05m;

    private const decimal TicksPerUsd = 10_000_000_000m;

    public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        var model = options?.ModelId ?? modelId;
        var current = settings(model);
        if (!current.Enabled || current.MonthlyBudgetUsd <= 0)
            throw new AiProviderException(AiErrorCategory.QuotaExhausted, "Grok is switched off or has no budget.");
        if (string.IsNullOrWhiteSpace(current.ApiKey))
            throw new AiProviderException(AiErrorCategory.Auth, "Grok has no API key configured.");
        if (current.InputUsdPerMillion is not > 0 || current.OutputUsdPerMillion is not > 0)
            throw new AiProviderException(AiErrorCategory.InvalidRequest, "This Grok model has no price in Ai:Models, so its cost cannot be limited.");

        var maxOutput = options?.MaxOutputTokens ?? DefaultMaxOutputTokens;
        var payload = Encoding.UTF8.GetBytes(BuildRequest(model, messages, options, maxOutput).ToJsonString());
        var worstCase = WorstCaseUsd(payload.Length, maxOutput, current);
        var reservation = await ReserveAsync(worstCase, current.MonthlyBudgetUsd, cancellationToken).ConfigureAwait(false);

        // Until something proves otherwise, assume the call was billed in full.
        var cost = worstCase;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(current.Endpoint, "v1/responses")) { Content = new ByteArrayContent(payload) };
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", current.ApiKey);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

            HttpResponseMessage response;
            try
            {
                response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            }
            catch (HttpRequestException ex)
            {
                throw new AiProviderException(AiErrorCategory.Transient, "Could not reach Grok.", null, ex);
            }

            using (response)
            {
                if (!response.IsSuccessStatusCode)
                {
                    var status = (int)response.StatusCode;
                    cost = Math.Min(worstCase, CostOfFailure(status, worstCase));
                    throw MapError(status, response.Headers, DateTimeOffset.UtcNow);
                }
                using var json = await ReadJsonAsync(response.Content, cancellationToken).ConfigureAwait(false);
                cost = ReadCost(json.RootElement, current) ?? worstCase;
                return ParseResponse(json.RootElement, model, cost);
            }
        }
        finally
        {
            await SettleAsync(reservation, cost).ConfigureAwait(false);
        }
    }

    private async Task<SpendReservation> ReserveAsync(decimal worstCase, decimal budget, CancellationToken cancellationToken)
    {
        SpendReservation? reservation;
        try
        {
            reservation = await ledger.ReserveAsync(GrokProvider.ProviderName, worstCase, budget, cancellationToken).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // Whatever is wrong with the ledger, the answer is the same: do not spend.
        catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
        {
            throw new AiProviderException(AiErrorCategory.Transient, "Grok's budget could not be checked, so nothing was sent.", null, ex);
        }
        return reservation ?? throw new AiProviderException(AiErrorCategory.QuotaExhausted, "Grok's monthly budget is used up.");
    }

    /// <summary>Runs even when the caller has gone away. If it fails, the worst case stays counted.</summary>
    private async Task SettleAsync(SpendReservation reservation, decimal cost)
    {
        try
        {
            await ledger.SettleAsync(reservation, cost, CancellationToken.None).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // A finished answer must not be lost because the bookkeeping failed.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            LogNotSettled(logger, ex.GetType().Name);
        }
    }

    /// <summary>
    /// The most a call can cost. A token is at least one byte, so the size of the body is an upper limit for the
    /// prompt. Only models that do not reason may be used: xAI's output limit does not cover reasoning tokens.
    /// </summary>
    internal static decimal WorstCaseUsd(int payloadBytes, int maxOutputTokens, GrokSettings price)
    {
        var tokens = (payloadBytes * price.InputUsdPerMillion!.Value + maxOutputTokens * price.OutputUsdPerMillion!.Value) / 1_000_000m;
        return (payloadBytes >= LongPromptTokens ? tokens * 2 : tokens) + RefusalFeeUsd;
    }

    /// <summary>A refused key, an unknown model and a rate limit do no work. A rejected request may carry the refusal fee. Anything else is unknown.</summary>
    internal static decimal CostOfFailure(int status, decimal worstCase) => status switch
    {
        401 or 404 or 405 or 415 or 429 => 0,
        >= 400 and < 500 => RefusalFeeUsd,
        _ => worstCase,
    };

    internal static JsonObject BuildRequest(string model, IEnumerable<ChatMessage> messages, ChatOptions? options, int maxOutputTokens)
    {
        var input = new JsonArray();
        foreach (var message in messages)
        {
            var role = message.Role == ChatRole.System ? "system" : message.Role == ChatRole.Assistant ? "assistant" : "user";
            input.Add(new JsonObject { ["role"] = role, ["content"] = message.Text });
        }
        // store false: xAI must not keep the conversation for later requests.
        var body = new JsonObject { ["model"] = model, ["input"] = input, ["max_output_tokens"] = maxOutputTokens, ["store"] = false, ["stream"] = false };
        if (options?.Temperature is { } temperature) body["temperature"] = temperature;
        if (options?.ResponseFormat is ChatResponseFormatJson json)
        {
            body["text"] = new JsonObject
            {
                ["format"] = json.Schema is { } schema
                    ? new JsonObject { ["type"] = "json_schema", ["name"] = SchemaName(json.SchemaName), ["schema"] = CleanSchema(schema), ["strict"] = true }
                    : new JsonObject { ["type"] = "json_object" },
            };
        }
        return body;
    }

    private static string SchemaName(string? name)
    {
        var clean = new string((name ?? "").Where(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-').ToArray());
        return clean.Length == 0 ? "result" : clean[..Math.Min(clean.Length, 64)];
    }

    private static JsonNode CleanSchema(JsonElement schema)
    {
        var node = JsonNode.Parse(schema.GetRawText())!;
        if (node is JsonObject obj) obj.Remove("$schema");
        return node;
    }

    private static async Task<JsonDocument> ReadJsonAsync(HttpContent content, CancellationToken cancellationToken)
    {
        try
        {
            var stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            await using (stream.ConfigureAwait(false))
            {
                return await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
            }
        }
        catch (JsonException ex)
        {
            throw new AiProviderException(AiErrorCategory.MalformedOutput, "Grok returned a body that is not JSON.", null, ex);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            throw new AiProviderException(AiErrorCategory.Transient, "The connection to Grok broke.", null, ex);
        }
    }

    /// <summary>The billed amount xAI reports, or the tokens at list price. Null when neither is there.</summary>
    internal static decimal? ReadCost(JsonElement root, GrokSettings price)
    {
        if (!root.TryGetObject("usage", out var usage)) return null;
        if (usage.TryGetProperty("cost_in_usd_ticks", out var ticks) && ticks.ValueKind == JsonValueKind.Number && ticks.TryGetInt64(out var t) && t >= 0)
            return t / TicksPerUsd;
        if (usage.Count("input_tokens", "prompt_tokens") is not { } input || usage.Count("output_tokens", "completion_tokens") is not { } output) return null;
        var tokens = (input * price.InputUsdPerMillion!.Value + output * price.OutputUsdPerMillion!.Value) / 1_000_000m;
        return input >= LongPromptTokens ? tokens * 2 : tokens;
    }

    internal static ChatResponse ParseResponse(JsonElement root, string requestedModel, decimal cost)
    {
        if (root.TryGetObject("error", out _))
            throw new AiProviderException(AiErrorCategory.Transient, "Grok failed while answering.");

        var text = new StringBuilder();
        var refused = false;
        if (root.TryGetProperty("output", out var output) && output.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in output.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object || item.Text("type") != "message") continue;
                if (!item.TryGetProperty("content", out var parts) || parts.ValueKind != JsonValueKind.Array) continue;
                foreach (var part in parts.EnumerateArray().Where(p => p.ValueKind == JsonValueKind.Object))
                {
                    if (part.Text("type") == "output_text") text.Append(part.Text("text"));
                    else if (part.Text("type") == "refusal") refused = true;
                }
            }
        }

        var stopped = root.TryGetObject("incomplete_details", out var details) ? details.Text("reason") : null;
        var reason = refused || stopped == "content_filter" ? ChatFinishReason.ContentFilter
            : stopped == "max_output_tokens" ? ChatFinishReason.Length
            : ChatFinishReason.Stop;
        if (reason == ChatFinishReason.Stop && root.Text("status") is "failed" or "cancelled")
            throw new AiProviderException(AiErrorCategory.Transient, "Grok did not finish the answer.");
        if (reason == ChatFinishReason.Stop && text.Length == 0)
            throw new AiProviderException(AiErrorCategory.MalformedOutput, "Grok returned an empty answer.");

        var response = new ChatResponse(new ChatMessage(ChatRole.Assistant, text.ToString()))
        {
            FinishReason = reason,
            ModelId = root.Text("model") ?? requestedModel,
            ResponseId = root.Text("id"),
            AdditionalProperties = new() { [CostProperty] = cost },
        };
        if (root.TryGetObject("usage", out var usage))
        {
            response.Usage = new UsageDetails
            {
                InputTokenCount = usage.Count("input_tokens", "prompt_tokens"),
                OutputTokenCount = usage.Count("output_tokens", "completion_tokens"),
                TotalTokenCount = usage.Count("total_tokens", "total_tokens"),
            };
        }
        return response;
    }

    /// <summary>Names the status only: xAI's own message can quote the request.</summary>
    internal static AiProviderException MapError(int status, HttpResponseHeaders headers, DateTimeOffset now)
    {
        string Describe(string what) => string.Create(CultureInfo.InvariantCulture, $"Grok {status}: {what}.");
        var retryAfter = headers.RetryAfter is { } ra ? ra.Delta ?? (ra.Date is { } date && date > now ? date - now : TimeSpan.Zero) : (TimeSpan?)null;
        return status switch
        {
            401 or 403 => new(AiErrorCategory.Auth, Describe("the key was refused or is not allowed to do this")),
            402 => new(AiErrorCategory.QuotaExhausted, Describe("the account has no credit left")),
            404 => new(AiErrorCategory.Transient, Describe("the model is not available")),
            408 or >= 500 => new(AiErrorCategory.Transient, Describe("no answer"), retryAfter),
            429 => new(AiErrorCategory.RateLimited, Describe("rate limited"), retryAfter),
            _ => new(AiErrorCategory.InvalidRequest, Describe("the request was rejected")),
        };
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("The Grok adapter does not stream: an answer's cost is known only once it is complete.");

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is null && serviceType == typeof(ChatClientMetadata) ? new ChatClientMetadata(GrokProvider.ProviderName, null, modelId)
        : serviceKey is null && serviceType.IsInstanceOfType(this) ? this
        : null;

    public void Dispose()
    {
        // The HttpClient belongs to GrokProvider.
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "The cost of a Grok call was not recorded ({Error}); its worst case stays counted")]
    private static partial void LogNotSettled(ILogger logger, string error);
}

file static class JsonReading
{
    public static bool TryGetObject(this JsonElement e, string name, out JsonElement value) =>
        e.TryGetProperty(name, out value) && value.ValueKind == JsonValueKind.Object;

    public static string? Text(this JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    public static long? Count(this JsonElement e, string name, string otherName) =>
        (e.TryGetProperty(name, out var v) || e.TryGetProperty(otherName, out v)) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) && n >= 0 ? n : null;
}
