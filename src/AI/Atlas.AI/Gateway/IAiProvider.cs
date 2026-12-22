using Atlas.AI.Contracts;
using Microsoft.Extensions.AI;

namespace Atlas.AI.Gateway;

/// <summary>
/// A provider adapter (Gemini, OpenRouter, Ollama, Grok from AI-M2 on). It hands out standard
/// Microsoft.Extensions.AI clients for a model, and reports failures as <see cref="AiProviderException"/>.
/// </summary>
public interface IAiProvider
{
    /// <summary>Matches the provider's name under Ai:Providers.</summary>
    string Name { get; }

    IChatClient GetChatClient(string modelId);

    IEmbeddingGenerator<string, Embedding<float>> GetEmbeddingGenerator(string modelId);
}

/// <summary>A provider failure, already sorted into the error taxonomy. Anything else an adapter throws counts as Transient.</summary>
public sealed class AiProviderException : Exception
{
    public AiProviderException(AiErrorCategory category, string message, TimeSpan? retryAfter = null, Exception? innerException = null)
        : base(message, innerException)
    {
        Category = category;
        RetryAfter = retryAfter;
    }

    public AiProviderException()
        : this(AiErrorCategory.Transient, "The provider failed.")
    {
    }

    public AiProviderException(string message)
        : this(AiErrorCategory.Transient, message)
    {
    }

    public AiProviderException(string message, Exception innerException)
        : this(AiErrorCategory.Transient, message, null, innerException)
    {
    }

    public AiErrorCategory Category { get; }

    public TimeSpan? RetryAfter { get; }
}
