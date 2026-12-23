namespace Atlas.AI.Configuration;

/// <summary>
/// The "Ai" configuration section. Everything here can change without a code change. Keys come only from
/// environment variables or user secrets, never from appsettings files in the repository.
/// </summary>
public sealed class AiOptions
{
    public const string Section = "Ai";

    /// <summary>Providers by name (Gemini, OpenRouter, Ollama, Grok, ...).</summary>
    public Dictionary<string, AiProviderOptions> Providers { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>For each task, the providers to try, in order.</summary>
    public Dictionary<string, List<string>> Routing { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Seed rows for the model registry (ai.model_registry). Each adapter milestone adds its verified models.</summary>
    public List<AiModelSeed> Models { get; init; } = [];

    public AiTimeoutOptions Timeouts { get; init; } = new();
}

/// <summary>One provider. A class, not a record, so the key can never end up in a generated ToString().</summary>
public sealed class AiProviderOptions
{
    public bool Enabled { get; init; }

    /// <summary>Secret. Set through an environment variable such as Ai__Providers__Gemini__ApiKey.</summary>
    public string? ApiKey { get; init; }

    public Uri? Endpoint { get; init; }

    /// <summary>
    /// The provider runs on infrastructure Atlas controls (Ollama). Only local providers may see private data
    /// without the person's consent. Set explicitly; never inferred from a name.
    /// </summary>
    public bool IsLocal { get; init; }

    /// <summary>Use only models marked free-tier eligible. On by default, so paid use is never the default.</summary>
    public bool FreeModelsOnly { get; init; } = true;

    /// <summary>For providers that cost money (Grok): monthly spend ceiling in US dollars. 0 means no budget.</summary>
    public decimal MonthlyBudgetUsd { get; init; }

    /// <summary>For providers that cost money (Grok): set only once a free allowance has been confirmed for this account.</summary>
    public bool FreeAllowanceVerified { get; init; }

    /// <summary>The provider charges for every call, so it may run only with a budget or a confirmed free allowance.</summary>
    public bool RequiresBudget { get; init; }

    /// <summary>Overrides Ai:Timeouts:ChatSeconds for this provider. Local models need longer: they load from disk and may run on a CPU.</summary>
    public int? ChatTimeoutSeconds { get; init; }

    /// <summary>Overrides Ai:Timeouts:EmbeddingSeconds for this provider.</summary>
    public int? EmbeddingTimeoutSeconds { get; init; }

    /// <summary>Requests a minute allowed across all of this provider's models. Limits for one model go in Ai:Models.</summary>
    public int? RequestsPerMinute { get; init; }

    /// <summary>Requests a day (UTC) allowed across all of this provider's models.</summary>
    public int? RequestsPerDay { get; init; }

    /// <summary>All of this provider's models draw on one allowance, so when one reports it used up, all of them wait.</summary>
    public bool SharedQuota { get; init; }
}

public sealed class AiTimeoutOptions
{
    public int ChatSeconds { get; init; } = 30;

    public int EmbeddingSeconds { get; init; } = 10;

    /// <summary>
    /// The longest one request may take across every provider tried. If the first provider alone is allowed
    /// longer (a local model), its own timeout is the limit instead.
    /// </summary>
    public int OverallSeconds { get; init; } = 60;
}

public enum StructuredOutputSupport
{
    None,
    JsonMode,
    NativeSchema,
}

public enum ModelStatus
{
    Active,
    Degraded,
    Disabled,
    Deprecated,
}

/// <summary>What one model can do, as last checked against the provider's documentation.</summary>
public sealed class AiModelSeed
{
    public string Provider { get; init; } = "";

    public string ModelId { get; init; } = "";

    public int ContextWindow { get; init; }

    public StructuredOutputSupport StructuredOutput { get; init; }

    public bool FunctionCalling { get; init; }

    public bool Vision { get; init; }

    /// <summary>Set for embedding models only.</summary>
    public int? EmbeddingDimension { get; init; }

    public bool FreeTierEligible { get; init; }

    /// <summary>List price in US dollars for a million input tokens. Needed for paid providers, to limit what a call can cost.</summary>
    public decimal? InputUsdPerMillion { get; init; }

    /// <summary>List price in US dollars for a million output tokens.</summary>
    public decimal? OutputUsdPerMillion { get; init; }

    public int? RequestsPerMinute { get; init; }

    public int? RequestsPerDay { get; init; }

    public int? TokensPerMinute { get; init; }

    public ModelStatus Status { get; init; } = ModelStatus.Active;

    /// <summary>Order within one provider: lower is tried first.</summary>
    public int Priority { get; init; } = 100;

    public DateOnly? LastVerified { get; init; }

    public string? Notes { get; init; }
}
