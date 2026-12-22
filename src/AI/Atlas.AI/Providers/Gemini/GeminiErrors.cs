using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Atlas.AI.Contracts;
using Atlas.AI.Gateway;

namespace Atlas.AI.Providers.Gemini;

/// <summary>
/// Sorts Gemini API errors into the gateway taxonomy, following Google's error table
/// (aistudio.google.com/docs/api-errors, checked 2026-12-22). Exception messages name the status only: Google's own
/// message text is never passed on, because it can quote the request.
/// </summary>
internal static class GeminiErrors
{
    public static AiProviderException Map(HttpStatusCode status, string body, RetryConditionHeaderValue? retryAfterHeader)
    {
        var (rpcStatus, reasons, message, retryDelay) = Read(body);
        var retryAfter = retryAfterHeader?.Delta ?? retryDelay;
        var code = (int)status;
        string Describe(string what) => string.Create(CultureInfo.InvariantCulture, $"Gemini {code} {rpcStatus ?? "unknown"}: {what}.");

        return code switch
        {
            // An invalid key answers 400 with reason API_KEY_INVALID; new auth keys answer 401 until they activate.
            400 when reasons.Contains("API_KEY_INVALID") => new(AiErrorCategory.Auth, Describe("the API key is not valid")),
            // Free tier not offered in this country: nothing another request could change.
            400 when rpcStatus == "FAILED_PRECONDITION" => new(AiErrorCategory.Auth, Describe("the account cannot use the API here")),
            400 => new(AiErrorCategory.InvalidRequest, Describe("the request was rejected")),
            401 or 403 => new(AiErrorCategory.Auth, Describe("the key was refused")),
            // Prepaid credit used up.
            402 => new(AiErrorCategory.QuotaExhausted, Describe("credit is used up")),
            // A model that is not (or no longer) available to this key: another provider may still answer.
            404 => new(AiErrorCategory.Transient, Describe("the model is not available")),
            429 when IsDaily(reasons, message) => new(AiErrorCategory.QuotaExhausted, Describe("the daily quota is used up"), retryAfter),
            429 => new(AiErrorCategory.RateLimited, Describe("rate limited"), retryAfter),
            >= 500 => new(AiErrorCategory.Transient, Describe("the service failed")),
            _ => new(AiErrorCategory.InvalidRequest, Describe("the request was rejected")),
        };
    }

    /// <summary>
    /// Google's generateContent docs do not document how to tell a per-minute limit from a daily one, so this
    /// looks for the quota id Google reports (for example "...PerDay...") and otherwise assumes a per-minute limit,
    /// the safer guess: a rate limit only cools the provider down, a quota would take it out for the day.
    /// </summary>
    private static bool IsDaily(IReadOnlyCollection<string> reasons, string? message) =>
        reasons.Any(r => r.Contains("PerDay", StringComparison.OrdinalIgnoreCase) || r.Contains("daily", StringComparison.OrdinalIgnoreCase))
        || (message is not null && (message.Contains("PerDay", StringComparison.OrdinalIgnoreCase) || message.Contains("per day", StringComparison.OrdinalIgnoreCase)));

    private static (string? Status, IReadOnlyCollection<string> Reasons, string? Message, TimeSpan? RetryDelay) Read(string body)
    {
        var reasons = new List<string>();
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (!doc.RootElement.TryGetProperty("error", out var error) || error.ValueKind != JsonValueKind.Object) return (null, reasons, null, null);
            string? Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            TimeSpan? delay = null;
            if (error.TryGetProperty("details", out var details) && details.ValueKind == JsonValueKind.Array)
            {
                foreach (var detail in details.EnumerateArray().Where(d => d.ValueKind == JsonValueKind.Object))
                {
                    if (Str(detail, "reason") is { } reason) reasons.Add(reason);
                    // google.rpc.QuotaFailure: violations[].quotaId / quotaMetric.
                    if (detail.TryGetProperty("violations", out var violations) && violations.ValueKind == JsonValueKind.Array)
                        foreach (var v in violations.EnumerateArray().Where(v => v.ValueKind == JsonValueKind.Object))
                            reasons.AddRange(new[] { Str(v, "quotaId"), Str(v, "quotaMetric") }.OfType<string>());
                    // google.rpc.RetryInfo: retryDelay as "12s" or "1.5s".
                    if (Str(detail, "retryDelay") is { } d && d.EndsWith('s')
                        && double.TryParse(d[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) && seconds is >= 0 and < 86_400)
                        delay = TimeSpan.FromSeconds(seconds);
                }
            }
            return (Str(error, "status"), reasons, Str(error, "message"), delay);
        }
        catch (JsonException)
        {
            return (null, reasons, null, null);
        }
    }
}
