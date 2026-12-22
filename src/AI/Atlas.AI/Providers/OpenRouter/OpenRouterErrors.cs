using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using Atlas.AI.Contracts;
using Atlas.AI.Gateway;

namespace Atlas.AI.Providers.OpenRouter;

/// <summary>
/// Sorts OpenRouter errors into the gateway taxonomy, following openrouter.ai/docs/api-reference/errors and
/// /limits (read 2026-12-22). Messages name the status and OpenRouter's error type only: the provider's message,
/// metadata.raw and flagged_input are never passed on, because they can quote the request.
/// </summary>
internal static class OpenRouterErrors
{
    /// <summary>A 429 whose reset is further away than this is treated as a used-up daily quota, not a short rate limit.</summary>
    internal static readonly TimeSpan DailyThreshold = TimeSpan.FromMinutes(5);

    public static AiProviderException Map(int status, string body, HttpResponseHeaders? headers, DateTimeOffset now)
    {
        var error = Read(body);
        return Classify(status, error, headers, now);
    }

    /// <summary>An error object inside a 200 body (top level or on the choice).</summary>
    public static AiProviderException FromBodyError(JsonElement error, HttpResponseHeaders? headers)
    {
        var info = ReadError(error);
        return Classify(info.Code ?? 502, info, headers, DateTimeOffset.UtcNow);
    }

    private static AiProviderException Classify(int status, ErrorInfo error, HttpResponseHeaders? headers, DateTimeOffset now)
    {
        var retryAfter = RetryAfter(headers, now);
        string Describe(string what) => string.Create(CultureInfo.InvariantCulture, $"OpenRouter {status} {error.Type ?? "error"}: {what}.");

        return status switch
        {
            400 or 413 or 422 => new(AiErrorCategory.InvalidRequest, Describe("the request was rejected")),
            401 => new(AiErrorCategory.Auth, Describe("the key was refused")),
            // Negative credit balance (which blocks free models too) or a spending limit.
            402 => new(AiErrorCategory.QuotaExhausted, Describe("credit or a spending limit is used up"), retryAfter),
            403 when error.IsModeration => new(AiErrorCategory.ContentFiltered, Describe("the request was declined by moderation")),
            403 when error.IsBudget => new(AiErrorCategory.QuotaExhausted, Describe("a budget limit is reached")),
            403 => new(AiErrorCategory.Auth, Describe("the key is not allowed to do this")),
            // Model removed or renamed: another provider may still answer.
            404 => new(AiErrorCategory.Transient, Describe("the model is not available")),
            408 => new(AiErrorCategory.Transient, Describe("the request timed out")),
            429 when retryAfter is { } wait && wait > DailyThreshold => new(AiErrorCategory.QuotaExhausted, Describe("the free daily request limit is used up"), wait),
            429 => new(AiErrorCategory.RateLimited, Describe("rate limited"), retryAfter),
            >= 500 => new(AiErrorCategory.Transient, Describe("no free provider could answer"), retryAfter),
            _ => new(AiErrorCategory.InvalidRequest, Describe("the request was rejected")),
        };
    }

    /// <summary>
    /// Retry-After first, then X-RateLimit-Reset (milliseconds since the Unix epoch), which OpenRouter sends
    /// instead of Retry-After for the free-model and daily limits.
    /// </summary>
    internal static TimeSpan? RetryAfter(HttpResponseHeaders? headers, DateTimeOffset now)
    {
        if (headers is null) return null;
        if (headers.RetryAfter is { } ra)
        {
            if (ra.Delta is { } delta) return delta;
            if (ra.Date is { } date) return date > now ? date - now : TimeSpan.Zero;
        }
        if (headers.TryGetValues("X-RateLimit-Reset", out var values)
            && long.TryParse(values.FirstOrDefault(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var ms) && ms > 0)
        {
            var reset = DateTimeOffset.FromUnixTimeMilliseconds(ms);
            var wait = reset - now;
            return wait > TimeSpan.Zero && wait < TimeSpan.FromDays(2) ? wait : TimeSpan.Zero;
        }
        return null;
    }

    private sealed record ErrorInfo(int? Code, string? Type, bool IsModeration, bool IsBudget);

    private static ErrorInfo Read(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object
                ? ReadError(error)
                : new(null, null, false, false);
        }
        catch (JsonException)
        {
            return new(null, null, false, false);
        }
    }

    private static ErrorInfo ReadError(JsonElement error)
    {
        int? code = error.TryGetProperty("code", out var c) && c.TryGetInt32(out var n) ? n : null;
        string? type = null;
        bool moderation = false, budget = false;
        if (error.TryGetProperty("metadata", out var meta) && meta.ValueKind == JsonValueKind.Object)
        {
            if (meta.TryGetProperty("error_type", out var t) && t.ValueKind == JsonValueKind.String) type = Safe(t.GetString());
            moderation = meta.TryGetProperty("reasons", out _) || meta.TryGetProperty("flagged_input", out _)
                || type is "content_policy_violation" or "refusal" || meta.TryGetProperty("patterns", out _);
            budget = meta.TryGetProperty("limit_source", out _);
        }
        return new(code, type, moderation, budget);
    }

    /// <summary>Error types are short identifiers; anything else is dropped rather than echoed.</summary>
    private static string? Safe(string? value) =>
        value is { Length: > 0 and <= 64 } && value.All(ch => char.IsAsciiLetterOrDigit(ch) || ch == '_') ? value : null;
}
