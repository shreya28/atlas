namespace Atlas.AI.Usage;

/// <summary>
/// A row of ai.usage_records: one try at one model, or a request that reached no model. It says what was asked for and how it
/// went, never who asked, what they wrote or what came back.
/// </summary>
public sealed class UsageRecord
{
    public const string Success = "Success";
    public const string Cancelled = "Cancelled";

    public Guid Id { get; init; } = Guid.CreateVersion7();

    /// <summary>The same for every try of one request.</summary>
    public Guid RequestId { get; init; }

    /// <summary>When the request began.</summary>
    public DateTimeOffset At { get; init; }

    public required string Task { get; init; }

    public required string Feature { get; init; }

    public string? Provider { get; init; }

    public string? Model { get; init; }

    /// <summary><see cref="Success"/>, <see cref="Cancelled"/> or the name of an AiErrorCategory.</summary>
    public required string Outcome { get; init; }

    public long LatencyMs { get; init; }

    public long? InputTokens { get; init; }

    public long? OutputTokens { get; init; }

    /// <summary>0 for free and local models; null if a paid call didn't say how much it used.</summary>
    public decimal? CostUsd { get; init; }

    /// <summary>The row that decided the request. Every request has exactly one.</summary>
    public bool IsFinal { get; init; }

    /// <summary>On the final row: the answer didn't come from the first choice.</summary>
    public bool WasFallback { get; init; }
}

/// <summary>A row of ai.evaluation_results: how one scenario of an evaluation went.</summary>
public sealed class EvaluationResult
{
    public Guid Id { get; init; } = Guid.CreateVersion7();

    public Guid RunId { get; init; }

    public required string Suite { get; init; }

    public DateTimeOffset At { get; init; }

    public required string Scenario { get; init; }

    public string? Provider { get; init; }

    public string? Model { get; init; }

    public required string Outcome { get; init; }

    public long LatencyMs { get; init; }

    /// <summary>JSON: the name of each score and its value from 0 to 1.</summary>
    public required string Scores { get; init; }
}
