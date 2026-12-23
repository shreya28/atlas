using Atlas.AI.Contracts;

namespace Atlas.AI.Configuration;

public enum TaskKind
{
    Chat,
    Embedding,
}

/// <summary>What a model must be able to do to be considered for a task (docs/AI_ARCHITECTURE.md §3).</summary>
public sealed record TaskRequirement(TaskKind Kind, bool StructuredOutput = false, int MinContextWindow = 0, int? EmbeddingDimension = null);

/// <summary>The tasks the gateway accepts. A task that is not here is refused, so typos cannot route anywhere.</summary>
public static class AiTaskCatalog
{
    public static IReadOnlyDictionary<string, TaskRequirement> All { get; } = new Dictionary<string, TaskRequirement>(StringComparer.Ordinal)
    {
        [AiTasks.ItineraryGenerate] = new(TaskKind.Chat, StructuredOutput: true, MinContextWindow: 32_000),
        [AiTasks.ItineraryEdit] = new(TaskKind.Chat, StructuredOutput: true, MinContextWindow: 32_000),
        [AiTasks.TripAssist] = new(TaskKind.Chat, StructuredOutput: true, MinContextWindow: 32_000),
        [AiTasks.SummarisePrivate] = new(TaskKind.Chat, MinContextWindow: 8_000),
        [AiTasks.ClassifyReport] = new(TaskKind.Chat, MinContextWindow: 4_000),
        [AiTasks.Embed] = new(TaskKind.Embedding, EmbeddingDimension: 768),
    };
}
