namespace Atlas.AI.Retrieval;

/// <summary>A passage that fits, with its place in each list (1 is best), or null where it is not in that list.</summary>
internal sealed record Ranked(Guid ChunkId, Guid DocumentId, int? ByWords, int? ByMeaning);

internal static class Fusion
{
    /// <summary>The usual constant for reciprocal-rank fusion. It keeps one first place from outweighing two good places.</summary>
    private const double K = 60;

    /// <summary>
    /// Merges the two lists by place, not by score, because the scores have nothing in common. An item counts once,
    /// with its best passage. Equal scores are ordered by id, so the same search always gives the same order.
    /// </summary>
    public static IReadOnlyList<(Guid ChunkId, Guid DocumentId, double Score)> Merge(IEnumerable<Ranked> ranked, int take) =>
        [.. ranked
            .Select(r => (r.ChunkId, r.DocumentId, Score: Part(r.ByWords) + Part(r.ByMeaning)))
            .GroupBy(r => r.DocumentId)
            .Select(g => g.OrderByDescending(r => r.Score).ThenBy(r => r.ChunkId).First())
            .OrderByDescending(r => r.Score).ThenBy(r => r.DocumentId)
            .Take(take)];

    private static double Part(int? place) => place is { } p ? 1 / (K + p) : 0;
}
