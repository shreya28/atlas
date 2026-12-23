using Atlas.AI.Contracts;
using Atlas.AI.Policy;
using Atlas.AI.Routing;

namespace Atlas.AI.Retrieval;

/// <summary>Turns text into vectors for the index, always with a local model: everything in the index is treated as private.</summary>
internal sealed class EmbeddingSpace(AiRouter router, IAiGateway gateway)
{
    private static readonly AiCaller Caller = new(null, "search");

    /// <summary>The model that vectors should be made with, or null when it can't be reached now. Never a stand-in: its vectors would be in another space.</summary>
    public async Task<string?> WantedModelAsync(CancellationToken ct)
    {
        var plan = await router.PlanAsync(AiTasks.Embed, DataClass.UserContentPrivate, AiConsent.None, ct).ConfigureAwait(false);
        return plan.Candidates is [{ AfterSkipped: false } first, ..] ? first.Key : null;
    }

    public Task<AiResult<IReadOnlyList<ReadOnlyMemory<float>>>> EmbedAsync(IReadOnlyList<string> texts, EmbedPurpose purpose, string model, CancellationToken ct) =>
        gateway.EmbedAsync(new AiEmbedRequest(AiTasks.Embed, DataClass.UserContentPrivate, Caller, texts, purpose, model), ct);
}
