using NpgsqlTypes;
using Pgvector;

namespace Atlas.AI.Retrieval;

/// <summary>What the index knows about one item of a source. The item itself lives in its own module.</summary>
public sealed class IndexedDocument
{
    public Guid Id { get; init; }

    public required string Source { get; init; }

    public Guid ItemId { get; init; }

    /// <summary>The only place where ownership is stored, so passages and vectors cannot disagree with it. Null: published.</summary>
    public Guid? OwnerId { get; init; }

    public required string Stamp { get; init; }

    public DateTimeOffset IndexedAt { get; init; }
}

/// <summary>A passage of at most about 500 tokens.</summary>
public sealed class IndexedChunk
{
    public Guid Id { get; init; }

    public Guid DocumentId { get; init; }

    public int Ordinal { get; init; }

    /// <summary>Title and context, repeated for each passage so that each can be understood alone.</summary>
    public required string Heading { get; init; }

    public required string Text { get; init; }

    public required NpgsqlTsVector Words { get; init; }
}

/// <summary>A passage's place in one model's space. During a change of model a passage has two.</summary>
public sealed class ChunkVector
{
    public const int Dimension = 768;

    public Guid ChunkId { get; init; }

    /// <summary>"Ollama/nomic-embed-text:v1.5". Vectors of different models cannot be compared.</summary>
    public required string Model { get; init; }

    public required Vector Embedding { get; init; }
}
