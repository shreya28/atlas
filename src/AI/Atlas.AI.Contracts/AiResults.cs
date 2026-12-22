namespace Atlas.AI.Contracts;

/// <summary>One error taxonomy for every provider (docs/AI_ARCHITECTURE.md §2), plus the gateway's own outcomes.</summary>
public enum AiErrorCategory
{
    /// <summary>5xx, timeout, connection reset. The next provider is tried.</summary>
    Transient,

    /// <summary>429. The next provider is tried.</summary>
    RateLimited,

    /// <summary>A daily or monthly cap is used up. The next provider is tried.</summary>
    QuotaExhausted,

    /// <summary>The request itself is wrong (400, too long). Not retried elsewhere.</summary>
    InvalidRequest,

    /// <summary>401 or 403: a key is wrong or revoked. Not retried elsewhere.</summary>
    Auth,

    /// <summary>A safety filter blocked the request or answer. Never routed around.</summary>
    ContentFiltered,

    /// <summary>The answer was not the JSON or shape asked for. The next provider is tried.</summary>
    MalformedOutput,

    /// <summary>No provider may see this data under the person's consent (for example private data and no local model).</summary>
    PolicyBlocked,

    /// <summary>No configured, enabled provider has a model that can do the task.</summary>
    NoProviderAvailable,
}

/// <summary>Who answered and how. The UI uses it to say, for example, that a local model was used.</summary>
public sealed record AiResponseMeta(
    string Provider,
    string Model,
    bool WasFallback,
    bool IsDeterministicFallback,
    long LatencyMs,
    long? InputTokens,
    long? OutputTokens);

/// <summary>One try at one provider and model, with how it ended (null outcome: it succeeded).</summary>
public sealed record AiAttempt(string Provider, string Model, AiErrorCategory? Outcome, long LatencyMs);

/// <summary>Why a request could not be answered. The message is safe to show; it never contains provider output.</summary>
public sealed record AiFailure(AiErrorCategory Category, string Message, IReadOnlyList<AiAttempt> Attempts);

public sealed class AiResult<T>
{
    private AiResult(T? value, AiResponseMeta? meta, AiFailure? failure, IReadOnlyList<AiAttempt> attempts)
    {
        Value = value;
        Meta = meta;
        Failure = failure;
        Attempts = attempts;
    }

    public T? Value { get; }

    public AiResponseMeta? Meta { get; }

    public AiFailure? Failure { get; }

    /// <summary>Every provider tried, in order, including the one that answered.</summary>
    public IReadOnlyList<AiAttempt> Attempts { get; }

    public bool Succeeded => Failure is null;

#pragma warning disable CA1000 // Factory methods on a generic result type are the clearest call site.
    public static AiResult<T> Success(T value, AiResponseMeta meta, IReadOnlyList<AiAttempt> attempts) => new(value, meta, null, attempts);

    public static AiResult<T> Fail(AiFailure failure) => new(default, null, failure, failure.Attempts);
#pragma warning restore CA1000
}

/// <summary>
/// The only way Atlas talks to AI. Callers name a task and a data class; the gateway picks a provider and model
/// that the policy allows and that can do the task, and reports which one answered.
/// </summary>
public interface IAiGateway
{
    Task<AiResult<string>> CompleteAsync(AiChatRequest request, CancellationToken cancellationToken);

    /// <summary>Asks for JSON matching <typeparamref name="T"/>'s schema and parses it. An answer that does not parse moves on to the next provider.</summary>
    Task<AiResult<T>> CompleteStructuredAsync<T>(AiChatRequest request, CancellationToken cancellationToken);

    Task<AiResult<IReadOnlyList<ReadOnlyMemory<float>>>> EmbedAsync(AiEmbedRequest request, CancellationToken cancellationToken);
}
