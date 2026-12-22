using Atlas.AI.Configuration;

namespace Atlas.AI.Registry;

/// <summary>A row of ai.model_registry: what one provider's model can do and whether it may be used.</summary>
public sealed class ModelRecord
{
    public Guid Id { get; init; } = Guid.CreateVersion7();

    public required string Provider { get; set; }

    public required string ModelId { get; set; }

    public int ContextWindow { get; set; }

    public StructuredOutputSupport StructuredOutput { get; set; }

    public bool FunctionCalling { get; set; }

    public bool Vision { get; set; }

    public int? EmbeddingDimension { get; set; }

    public bool FreeTierEligible { get; set; }

    public int? RequestsPerMinute { get; set; }

    public int? RequestsPerDay { get; set; }

    public int? TokensPerMinute { get; set; }

    public ModelStatus Status { get; set; }

    /// <summary>Order within one provider: lower is tried first.</summary>
    public int Priority { get; set; } = 100;

    public DateOnly? LastVerified { get; set; }

    public string? Notes { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    internal void CopyFrom(AiModelSeed seed, DateTimeOffset now)
    {
        ContextWindow = seed.ContextWindow;
        StructuredOutput = seed.StructuredOutput;
        FunctionCalling = seed.FunctionCalling;
        Vision = seed.Vision;
        EmbeddingDimension = seed.EmbeddingDimension;
        FreeTierEligible = seed.FreeTierEligible;
        RequestsPerMinute = seed.RequestsPerMinute;
        RequestsPerDay = seed.RequestsPerDay;
        TokensPerMinute = seed.TokensPerMinute;
        Status = seed.Status;
        Priority = seed.Priority;
        LastVerified = seed.LastVerified;
        Notes = seed.Notes;
        UpdatedAt = now;
    }

    internal bool SameAs(AiModelSeed seed) =>
        ContextWindow == seed.ContextWindow && StructuredOutput == seed.StructuredOutput && FunctionCalling == seed.FunctionCalling
        && Vision == seed.Vision && EmbeddingDimension == seed.EmbeddingDimension && FreeTierEligible == seed.FreeTierEligible
        && RequestsPerMinute == seed.RequestsPerMinute && RequestsPerDay == seed.RequestsPerDay && TokensPerMinute == seed.TokensPerMinute
        && Status == seed.Status && Priority == seed.Priority && LastVerified == seed.LastVerified && Notes == seed.Notes;
}
