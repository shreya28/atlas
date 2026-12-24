using System.Security.Cryptography;
using System.Text.Json;
using Atlas.AI.Configuration;
using Atlas.AI.Contracts;
using Atlas.AI.Resilience;
using Atlas.AI.Routing;
using Atlas.AI.Usage;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Atlas.AI.Gateway;

/// <summary>
/// The AI Gateway (AI-M1): checks the request, reads consent, asks the router for allowed candidates, and tries
/// them in order. A candidate that fails in a way another provider could fix (Transient, RateLimited,
/// QuotaExhausted, MalformedOutput) passes the request on; one that fails because of the request itself
/// (InvalidRequest, Auth, ContentFiltered) ends it. Only the last candidate is retried, once, because trying
/// another provider is better than repeating a failing one. Identical requests running at the same time share one
/// call. Prompts and answers are never logged. Every try is noted in ai.usage_records (AI-M9), without saying who asked.
/// </summary>
internal sealed partial class AiGateway(
    AiRouter router,
    ProviderHealth health,
    InFlightRequests inFlight,
    IAiConsentReader consent,
    IOptionsMonitor<AiOptions> options,
    IUsageLog usage,
    TimeProvider clock,
    ILogger<AiGateway> logger) : IAiGateway
{
    internal const int MaxMessages = 200;
    internal const int MaxEmbeddingInputs = 256;

    // Complete from the start: making a schema fills in a missing resolver, which fails if another request is already using these.
    private static readonly JsonSerializerOptions Json = ReadOnlyOptions();

    private static JsonSerializerOptions ReadOnlyOptions()
    {
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web) { TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver() };
        json.MakeReadOnly();
        return json;
    }

    public Task<AiResult<string>> CompleteAsync(AiChatRequest request, CancellationToken cancellationToken) =>
        RunChatAsync(request, structuredFor: null, parse: text => text, cancellationToken);

    public Task<AiResult<T>> CompleteStructuredAsync<T>(AiChatRequest request, CancellationToken cancellationToken) =>
        RunChatAsync(request, structuredFor: typeof(T), parse: ParseJson<T>, cancellationToken);

    public async Task<AiResult<IReadOnlyList<ReadOnlyMemory<float>>>> EmbedAsync(AiEmbedRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var invalid = CheckCommon(request.Task, request.Caller, TaskKind.Embedding)
            ?? (request.Inputs is null || request.Inputs.Count == 0 ? "Give at least one text to embed." : null)
            ?? (request.Inputs!.Count > MaxEmbeddingInputs ? $"Embed at most {MaxEmbeddingInputs} texts at a time." : null);
        if (invalid is not null) return AiResult<IReadOnlyList<ReadOnlyMemory<float>>>.Fail(new(AiErrorCategory.InvalidRequest, invalid, []));

        var inputs = request.Inputs!;
        var dimension = AiTaskCatalog.All[request.Task].EmbeddingDimension;
        return await RunSharedAsync<IReadOnlyList<ReadOnlyMemory<float>>>(
            request.Task, request.DataClass, request.Caller, new { inputs, request.Purpose, request.Model },
            candidate => ProviderOptions(candidate)?.EmbeddingTimeoutSeconds ?? options.CurrentValue.Timeouts.EmbeddingSeconds,
            async (candidate, tokens, ct) =>
            {
                var embedOptions = new EmbeddingGenerationOptions
                {
                    ModelId = candidate.Model,
                    AdditionalProperties = new() { [Providers.Ollama.OllamaEmbeddingGenerator.PurposeProperty] = request.Purpose },
                };
                var generator = candidate.Adapter.GetEmbeddingGenerator(candidate.Model);
                var embeddings = await generator.GenerateAsync(inputs, embedOptions, ct).ConfigureAwait(false);
                tokens.Input = embeddings.Usage?.InputTokenCount;
                if (embeddings.Count != inputs.Count || embeddings.Any(e => e.Vector.Length != dimension))
                    throw new AiProviderException(AiErrorCategory.MalformedOutput, "The embeddings had the wrong count or dimension.");
                return [.. embeddings.Select(e => e.Vector)];
            },
            cancellationToken,
            request.Model).ConfigureAwait(false);
    }

    private async Task<AiResult<T>> RunChatAsync<T>(AiChatRequest request, Type? structuredFor, Func<string, T> parse, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var invalid = CheckCommon(request.Task, request.Caller, TaskKind.Chat)
            ?? (string.IsNullOrWhiteSpace(request.SystemPrompt) ? "A system prompt is required." : null)
            ?? (request.Messages is null || request.Messages.Count == 0 ? "Give at least one message." : null)
            ?? (request.Messages!.Count > MaxMessages ? $"Send at most {MaxMessages} messages." : null)
            ?? (request.MaxOutputTokens is <= 0 ? "MaxOutputTokens must be positive." : null)
            ?? (request.Temperature is < 0 or > 2 ? "Temperature must be between 0 and 2." : null);
        if (invalid is not null) return AiResult<T>.Fail(new(AiErrorCategory.InvalidRequest, invalid, []));

        var messages = new List<ChatMessage> { new(ChatRole.System, request.SystemPrompt) };
        messages.AddRange(request.Messages!.Select(m => new ChatMessage(m.Role == AiRole.Assistant ? ChatRole.Assistant : ChatRole.User, m.Text)));
        var schema = structuredFor is null ? (JsonElement?)null : AIJsonUtilities.CreateJsonSchema(structuredFor, serializerOptions: Json);

        return await RunSharedAsync<T>(
            request.Task, request.DataClass, request.Caller,
            new { structured = structuredFor is not null, request.SystemPrompt, request.Messages, request.MaxOutputTokens, request.Temperature },
            candidate => ProviderOptions(candidate)?.ChatTimeoutSeconds ?? options.CurrentValue.Timeouts.ChatSeconds,
            async (candidate, tokens, ct) =>
            {
                var chatOptions = new ChatOptions
                {
                    ModelId = candidate.Model,
                    MaxOutputTokens = request.MaxOutputTokens,
                    Temperature = request.Temperature,
                    ResponseFormat = schema is null ? null
                        : candidate.Record.StructuredOutput == StructuredOutputSupport.NativeSchema
                            ? ChatResponseFormat.ForJsonSchema(schema.Value, structuredFor!.Name)
                            : ChatResponseFormat.Json,
                };
                var response = await candidate.Adapter.GetChatClient(candidate.Model).GetResponseAsync(messages, chatOptions, ct).ConfigureAwait(false);
                // Noted before the answer is checked: an answer that is no use was paid for all the same.
                (tokens.Input, tokens.Output) = (response.Usage?.InputTokenCount, response.Usage?.OutputTokenCount);
                if (response.FinishReason == ChatFinishReason.ContentFilter)
                    throw new AiProviderException(AiErrorCategory.ContentFiltered, "The provider's safety filter blocked this request.");
                if (string.IsNullOrWhiteSpace(response.Text))
                    throw new AiProviderException(AiErrorCategory.MalformedOutput, "The provider returned an empty answer.");
                return parse(response.Text);
            },
            cancellationToken).ConfigureAwait(false);
    }

    private AiProviderOptions? ProviderOptions(RouteCandidate candidate) => options.CurrentValue.Providers.GetValueOrDefault(candidate.Provider);

    /// <summary>
    /// Shares one call between identical requests that overlap. Only public requests are shared between people;
    /// a guest's own data has no owner to compare, so it is never shared.
    /// </summary>
    private Task<AiResult<T>> RunSharedAsync<T>(
        string task,
        DataClass dataClass,
        AiCaller caller,
        object content,
        Func<RouteCandidate, int> timeoutSeconds,
        Func<RouteCandidate, TokenCount, CancellationToken, Task<T>> call,
        CancellationToken cancellationToken,
        string? onlyModel = null)
    {
        if (dataClass != DataClass.Public && caller.UserId is null)
            return RunAsync(task, dataClass, caller, timeoutSeconds, call, onlyModel, cancellationToken);
        var owner = dataClass == DataClass.Public ? null : caller.UserId;
        var key = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { task, dataClass, owner, caller.Feature, content }, Json)));
        return inFlight.RunAsync(key, ct => RunAsync(task, dataClass, caller, timeoutSeconds, call, onlyModel, ct), cancellationToken);
    }

    /// <summary>What a call used, as far as the provider said.</summary>
    private sealed class TokenCount
    {
        public long? Input { get; set; }

        public long? Output { get; set; }
    }

    private sealed record Try(string Provider, string Model, string Outcome, long LatencyMs, TokenCount Tokens);

    /// <summary>Runs the request and notes how it went, however it ends.</summary>
    private async Task<AiResult<T>> RunAsync<T>(
        string task,
        DataClass dataClass,
        AiCaller caller,
        Func<RouteCandidate, int> timeoutSeconds,
        Func<RouteCandidate, TokenCount, CancellationToken, Task<T>> call,
        string? onlyModel,
        CancellationToken cancellationToken)
    {
        var at = clock.GetUtcNow();
        var tries = new List<Try>();
        // Until there is an answer: something of our own went wrong, or the caller left.
        var ending = nameof(AiErrorCategory.Transient);
        var fallback = false;
        try
        {
            var result = await TryAllAsync(task, dataClass, caller, timeoutSeconds, call, onlyModel, tries, cancellationToken).ConfigureAwait(false);
            ending = result.Failure?.Category.ToString() ?? UsageRecord.Success;
            fallback = result.Meta?.WasFallback == true;
            return result;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            ending = UsageRecord.Cancelled;
            throw;
        }
        finally
        {
            usage.Add(Records(task, caller.Feature, at, tries, ending, fallback));
        }
    }

    /// <summary>A row for each try. If the last try isn't what decided the request, one more row without a model says what did.</summary>
    private List<UsageRecord> Records(string task, string feature, DateTimeOffset at, List<Try> tries, string ending, bool fallback)
    {
        var request = Guid.CreateVersion7();
        var decided = tries.Count > 0 && tries[^1].Outcome == ending;
        var rows = tries.Select((t, i) => new UsageRecord
        {
            RequestId = request,
            At = at,
            Task = task,
            Feature = feature,
            Provider = t.Provider,
            Model = t.Model,
            Outcome = t.Outcome,
            LatencyMs = t.LatencyMs,
            InputTokens = t.Tokens.Input,
            OutputTokens = t.Tokens.Output,
            CostUsd = Cost(t),
            IsFinal = decided && i == tries.Count - 1,
            WasFallback = decided && i == tries.Count - 1 && fallback,
        }).ToList();
        if (!decided) rows.Add(new UsageRecord { RequestId = request, At = at, Task = task, Feature = feature, Outcome = ending, CostUsd = 0, IsFinal = true });
        return rows;
    }

    /// <summary>At list prices. Only providers that charge for every call cost anything.</summary>
    private decimal? Cost(Try t)
    {
        var current = options.CurrentValue;
        if (current.Providers.GetValueOrDefault(t.Provider)?.RequiresBudget != true) return 0;
        var price = current.Models.FirstOrDefault(m => m.ModelId == t.Model && string.Equals(m.Provider, t.Provider, StringComparison.OrdinalIgnoreCase));
        return price is { InputUsdPerMillion: { } input, OutputUsdPerMillion: { } output } && t.Tokens is { Input: { } read, Output: { } written }
            ? (read * input + written * output) / 1_000_000m
            : null;
    }

    private async Task<AiResult<T>> TryAllAsync<T>(
        string task,
        DataClass dataClass,
        AiCaller caller,
        Func<RouteCandidate, int> timeoutSeconds,
        Func<RouteCandidate, TokenCount, CancellationToken, Task<T>> call,
        string? onlyModel,
        List<Try> tries,
        CancellationToken cancellationToken)
    {
        var personConsent = dataClass == DataClass.Public || caller.UserId is not { } userId
            ? AiConsent.None
            : await consent.GetAsync(userId, caller.Feature, cancellationToken).ConfigureAwait(false);
        var plan = await router.PlanAsync(task, dataClass, personConsent, cancellationToken).ConfigureAwait(false);
        if (onlyModel is not null)
        {
            plan = plan with { Candidates = [.. plan.Candidates.Where(c => c.Key == onlyModel)] };
        }

        if (plan.Candidates.Count == 0)
        {
            var blocked = !plan.AnyTemporarilyOut && plan.Exclusions.Any(e => e.Reason == ExclusionReason.Policy);
            if (logger.IsEnabled(LogLevel.Warning))
            {
                var summary = string.Join("; ", plan.Exclusions.Select(e => $"{e.Provider}: {e.Reason}"));
                LogNoCandidate(logger, task, dataClass, summary);
            }
            return AiResult<T>.Fail(blocked
                ? new(AiErrorCategory.PolicyBlocked, "No AI provider that may see this data is available.", [])
                : new(AiErrorCategory.NoProviderAvailable, "No AI provider is available for this right now.", []));
        }

        var attempts = new List<AiAttempt>();
        AiErrorCategory? last = null;
        var skipped = false;
        var began = clock.GetTimestamp();
        var budget = TimeSpan.FromSeconds(Math.Max(options.CurrentValue.Timeouts.OverallSeconds, timeoutSeconds(plan.Candidates[0])));

        AiResult<T> OutOfTime()
        {
            LogOutOfTime(logger, task, (long)budget.TotalSeconds);
            return AiResult<T>.Fail(new(last ?? AiErrorCategory.Transient, "The AI took too long. Try again in a moment.", attempts));
        }

        for (var i = 0; i < plan.Candidates.Count; i++)
        {
            var candidate = plan.Candidates[i];
            for (var retried = false; ; retried = true)
            {
                var remaining = budget - clock.GetElapsedTime(began);
                if (remaining <= TimeSpan.Zero)
                {
                    return OutOfTime();
                }
                // Things may have changed since the plan was made, for example another request used the last of the quota.
                if (health.TryStart(candidate.Provider, candidate.Record) is not null)
                {
                    skipped = true;
                    break;
                }

                var ownTimeout = TimeSpan.FromSeconds(timeoutSeconds(candidate));
                var cutShort = remaining < ownTimeout;
                var started = clock.GetTimestamp();
                using var timer = new CancellationTokenSource(cutShort ? remaining : ownTimeout, clock);
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timer.Token);
                AiErrorCategory outcome;
                var tokens = new TokenCount();
                TimeSpan? retryAfter = null;
                var timedOut = false;
                try
                {
                    var value = await call(candidate, tokens, linked.Token).ConfigureAwait(false);
                    health.Report(candidate.Provider, candidate.Model, null);
                    var latency = (long)clock.GetElapsedTime(started).TotalMilliseconds;
                    var fallback = skipped || candidate.AfterSkipped || attempts.Any(a => a.Provider != candidate.Provider || a.Model != candidate.Model);
                    attempts.Add(new(candidate.Provider, candidate.Model, null, latency));
                    tries.Add(new(candidate.Provider, candidate.Model, UsageRecord.Success, latency, tokens));
                    LogSuccess(logger, task, candidate.Provider, candidate.Model, latency);
                    var meta = new AiResponseMeta(candidate.Provider, candidate.Model, fallback, IsDeterministicFallback: false, latency, tokens.Input, tokens.Output);
                    return AiResult<T>.Success(value, meta, attempts);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    health.Abandon(candidate.Provider, candidate.Model);
                    tries.Add(new(candidate.Provider, candidate.Model, UsageRecord.Cancelled, (long)clock.GetElapsedTime(started).TotalMilliseconds, tokens));
                    throw;
                }
                catch (OperationCanceledException)
                {
                    outcome = AiErrorCategory.Transient; // Our own timeout.
                    timedOut = timer.IsCancellationRequested;
                }
                catch (AiProviderException ex)
                {
                    outcome = ex.Category;
                    retryAfter = ex.RetryAfter;
                }
                catch (JsonException)
                {
                    outcome = AiErrorCategory.MalformedOutput;
                }
#pragma warning disable CA1031 // An adapter bug or network fault must not take the caller down; it counts as Transient.
                catch (Exception)
#pragma warning restore CA1031
                {
                    outcome = AiErrorCategory.Transient;
                }

                // Running out of the overall time is not the provider's fault.
                if (timedOut && cutShort) health.Abandon(candidate.Provider, candidate.Model);
                else health.Report(candidate.Provider, candidate.Model, outcome, retryAfter);

                var elapsed = (long)clock.GetElapsedTime(started).TotalMilliseconds;
                attempts.Add(new(candidate.Provider, candidate.Model, outcome, elapsed));
                tries.Add(new(candidate.Provider, candidate.Model, outcome.ToString(), elapsed, tokens));
                LogFailure(logger, task, candidate.Provider, candidate.Model, outcome, elapsed);
                last = outcome;
                // Timers can fire a fraction of a millisecond early, so do not ask the clock whether time is left.
                if (timedOut && cutShort) return OutOfTime();
                if (!FallsThrough(outcome))
                    return AiResult<T>.Fail(new(outcome, MessageFor(outcome), attempts));

                var worthRepeating = outcome is AiErrorCategory.Transient or AiErrorCategory.MalformedOutput && !timedOut;
                if (retried || !worthRepeating || i < plan.Candidates.Count - 1) break;
                await Task.Delay(TimeSpan.FromMilliseconds(Random.Shared.Next(200, 500)), clock, cancellationToken).ConfigureAwait(false);
            }
        }

        return last is { } category
            ? AiResult<T>.Fail(new(category, "Every AI provider that could answer failed. Try again in a moment.", attempts))
            : AiResult<T>.Fail(new(AiErrorCategory.NoProviderAvailable, "No AI provider is available for this right now.", attempts));
    }

    /// <summary>Failures another provider might not have. The others are about the request itself and end it.</summary>
    internal static bool FallsThrough(AiErrorCategory category) => category is
        AiErrorCategory.Transient or AiErrorCategory.RateLimited or AiErrorCategory.QuotaExhausted or AiErrorCategory.MalformedOutput;

    private static string MessageFor(AiErrorCategory category) => category switch
    {
        AiErrorCategory.InvalidRequest => "The AI request was not valid.",
        AiErrorCategory.Auth => "An AI provider is misconfigured. An administrator has to fix it.",
        AiErrorCategory.ContentFiltered => "This request can't be answered.",
        _ => "The AI request failed.",
    };

    private static string? CheckCommon(string task, AiCaller caller, TaskKind kind)
    {
        if (string.IsNullOrWhiteSpace(task) || !AiTaskCatalog.All.TryGetValue(task, out var requirement)) return $"Unknown AI task '{task}'.";
        if (requirement.Kind != kind) return $"'{task}' is not a {kind} task.";
        if (caller is null || string.IsNullOrWhiteSpace(caller.Feature)) return "Say which feature is asking.";
        return null;
    }

    private static T ParseJson<T>(string text)
    {
        var json = text.Trim();
        // Some models wrap JSON in a Markdown fence even in JSON mode; one surrounding fence is accepted.
        if (json.StartsWith("```", StringComparison.Ordinal))
        {
            var firstLine = json.IndexOf('\n', StringComparison.Ordinal);
            var lastFence = json.LastIndexOf("```", StringComparison.Ordinal);
            if (firstLine < 0 || lastFence <= firstLine) throw new AiProviderException(AiErrorCategory.MalformedOutput, "Unclosed code fence.");
            json = json[(firstLine + 1)..lastFence].Trim();
        }
        return JsonSerializer.Deserialize<T>(json, Json) ?? throw new AiProviderException(AiErrorCategory.MalformedOutput, "The answer was empty JSON.");
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "AI {Task} answered by {Provider}/{Model} in {LatencyMs} ms")]
    private static partial void LogSuccess(ILogger logger, string task, string provider, string model, long latencyMs);

    [LoggerMessage(Level = LogLevel.Warning, Message = "AI {Task} failed at {Provider}/{Model}: {Outcome} after {LatencyMs} ms")]
    private static partial void LogFailure(ILogger logger, string task, string provider, string model, AiErrorCategory outcome, long latencyMs);

    [LoggerMessage(Level = LogLevel.Warning, Message = "AI {Task} stopped: the {Seconds} s allowed for the whole request ran out")]
    private static partial void LogOutOfTime(ILogger logger, string task, long seconds);

    [LoggerMessage(Level = LogLevel.Warning, Message = "AI {Task} ({DataClass}) has no provider to try: {Exclusions}")]
    private static partial void LogNoCandidate(ILogger logger, string task, DataClass dataClass, string exclusions);
}

/// <summary>Until the product records consent (M6), nobody has consented: cloud models see public data only.</summary>
internal sealed class NoConsentReader : IAiConsentReader
{
    public Task<AiConsent> GetAsync(Guid userId, string feature, CancellationToken cancellationToken) => Task.FromResult(AiConsent.None);
}
