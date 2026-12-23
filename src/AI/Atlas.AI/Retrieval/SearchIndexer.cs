using Atlas.AI.Contracts;
using Atlas.AI.Persistence;
using Atlas.SharedKernel.Domain;
using Atlas.SharedKernel.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Atlas.AI.Retrieval;

/// <summary>
/// Keeps the index in step with the sources. Text is findable by words as soon as it is stored; vectors follow when
/// the local model has time, and their absence never holds anything up.
/// </summary>
internal sealed partial class SearchIndexer(
    AiDbContext db, IEnumerable<ISearchSource> sources, ChangeQueue queue, EmbeddingSpace space, TimeProvider clock, ILogger<SearchIndexer> logger)
{
    private const int PageSize = 500;
    private const int BatchSize = 50;

    /// <summary>Small, so that one slow batch on an ordinary processor stays well inside the time limit.</summary>
    private const int EmbedBatch = 8;

    /// <summary>Indexes what the modules said has changed.</summary>
    public async Task ApplyChangesAsync(CancellationToken ct)
    {
        var changes = queue.TakeAll();
        try
        {
            foreach (var group in changes.GroupBy(c => c.Source))
            {
                if (sources.SingleOrDefault(s => s.Name == group.Key) is { } source)
                {
                    await IndexAsync(source, [.. group.Select(c => c.Id)], ct).ConfigureAwait(false);
                }
            }
        }
        catch
        {
            foreach (var group in changes.GroupBy(c => c.Source))
            {
                queue.Add(group.Key, group.Select(c => c.Id)); // Doing one twice is harmless.
            }

            throw;
        }
    }

    /// <summary>Compares the whole index with the sources and puts right whatever differs.</summary>
    public async Task ReconcileAsync(CancellationToken ct)
    {
        var names = sources.Select(s => s.Name).ToList();
        await db.Documents.Where(d => !names.Contains(d.Source)).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        foreach (var source in sources)
        {
            Guid? after = null;
            while (true)
            {
                var stamps = await source.StampsAsync(after, PageSize, ct).ConfigureAwait(false);
                var known = db.Documents.AsNoTracking().Where(d => d.Source == source.Name);
                if (after is { } from)
                {
                    known = known.Where(d => d.ItemId.CompareTo(from) > 0);
                }

                var last = stamps.Count == PageSize;
                if (last)
                {
                    var to = stamps[^1].Id;
                    known = known.Where(d => d.ItemId.CompareTo(to) <= 0);
                }

                var indexed = await known.ToDictionaryAsync(d => d.ItemId, d => d.Stamp, ct).ConfigureAwait(false);
                var wrong = stamps.Where(s => indexed.GetValueOrDefault(s.Id) != Versioned(s.Stamp)).Select(s => s.Id)
                    .Concat(indexed.Keys.Except(stamps.Select(s => s.Id))).ToList();
                await IndexAsync(source, wrong, ct).ConfigureAwait(false);
                if (!last)
                {
                    break;
                }

                after = stamps[^1].Id;
            }
        }
    }

    /// <summary>
    /// Makes the vectors that are missing. When the wanted model has changed, new vectors are added next to the old
    /// ones, which search goes on using; they are removed once every passage has its new one. False: the model did not answer.
    /// </summary>
    public async Task<bool> EmbedMissingAsync(CancellationToken ct)
    {
        while (!queue.HasWaiting) // New text first; the worker comes back here right after it.
        {
            // Asked every time: a model that has become unwell is left alone.
            if (await space.WantedModelAsync(ct).ConfigureAwait(false) is not { } model)
            {
                return false;
            }

            var refused = queue.Refused.ToList();
            var batch = await db.Chunks.AsNoTracking()
                .Where(c => !refused.Contains(c.Id) && !db.Vectors.Any(v => v.ChunkId == c.Id && v.Model == model))
                .OrderBy(c => c.Id).Take(EmbedBatch).Select(c => new Passage(c.Id, c.Heading + "\n" + c.Text)).ToListAsync(ct).ConfigureAwait(false);
            if (batch.Count == 0)
            {
                var old = await db.Vectors.Where(v => v.Model != model).ExecuteDeleteAsync(ct).ConfigureAwait(false);
                if (old > 0)
                {
                    LogSwitched(model, old);
                }

                return true;
            }

            var outcome = await EmbedAsync(batch, model, ct).ConfigureAwait(false);
            if (IsRefusal(outcome))
            {
                foreach (var passage in batch) // One of them is the trouble; the others shouldn't suffer for it.
                {
                    outcome = await EmbedAsync([passage], model, ct).ConfigureAwait(false);
                    if (IsRefusal(outcome))
                    {
                        queue.Refused.Add(passage.Id);
                        LogRefused(passage.Id, outcome!.Value);
                        outcome = null;
                    }
                    else if (outcome is not null)
                    {
                        break;
                    }
                }
            }

            if (outcome is { } failure)
            {
                LogUnavailable(failure);
                return false;
            }
        }

        return true;
    }

    private static bool IsRefusal(AiErrorCategory? outcome) => outcome is AiErrorCategory.InvalidRequest or AiErrorCategory.MalformedOutput;

    private static string Versioned(string stamp) => $"{Chunker.Version}:{stamp}";

    private async Task<AiErrorCategory?> EmbedAsync(IReadOnlyList<Passage> batch, string model, CancellationToken ct)
    {
        var result = await space.EmbedAsync([.. batch.Select(p => p.Text)], EmbedPurpose.Document, model, ct).ConfigureAwait(false);
        if (result.Failure is { } failure)
        {
            return failure.Category;
        }

        for (var i = 0; i < batch.Count; i++)
        {
            var (id, vector) = (batch[i].Id, result.Value![i].ToArray());
            // From the passage itself, so that nothing is stored for one that was deleted meanwhile.
            await db.Database.ExecuteSqlAsync(
                $"INSERT INTO ai.chunk_vectors (chunk_id, model, embedding) SELECT c.id, {model}, {vector}::real[]::vector FROM ai.chunks c WHERE c.id = {id} ON CONFLICT DO NOTHING", ct).ConfigureAwait(false);
        }

        return null;
    }

    private async Task IndexAsync(ISearchSource source, IReadOnlyList<Guid> ids, CancellationToken ct)
    {
        foreach (var batch in ids.Order().Chunk(BatchSize))
        {
            await db.InTransactionAsync(async () =>
            {
                await IndexLocks.ForWritingAsync(db, source.Name, batch, ct).ConfigureAwait(false);

                // Read only once the locks are held: whoever deletes an item afterwards waits, and then removes what is written here.
                var documents = await source.LoadAsync(batch, ct).ConfigureAwait(false);
                var known = await db.Documents.AsNoTracking().Where(d => d.Source == source.Name && batch.Contains(d.ItemId)).ToDictionaryAsync(d => d.ItemId, ct).ConfigureAwait(false);
                var changed = documents.Where(d => !known.TryGetValue(d.Id, out var k) || k.Stamp != Versioned(d.Stamp) || k.OwnerId != d.OwnerId).ToList();
                var outdated = known.Keys.Except(documents.Select(d => d.Id)).Concat(changed.Select(d => d.Id)).ToList();
                await db.Documents.Where(d => d.Source == source.Name && outdated.Contains(d.ItemId)).ExecuteDeleteAsync(ct).ConfigureAwait(false);
                foreach (var document in changed)
                {
                    await InsertAsync(source.Name, document, ct).ConfigureAwait(false);
                }
            }, ct).ConfigureAwait(false);
        }
    }

    private async Task InsertAsync(string source, SearchDocument document, CancellationToken ct)
    {
        var id = Ids.New();
        await db.Database.ExecuteSqlAsync(
            $"INSERT INTO ai.documents (id, source, item_id, owner_id, stamp, indexed_at) VALUES ({id}, {source}, {document.Id}, {document.OwnerId}, {Versioned(document.Stamp)}, {clock.GetUtcNow()})", ct).ConfigureAwait(false);
        var passages = Chunker.Split(document.Text);
        var heading = $"{document.Title}\n{document.Context}".Trim();
        var (title, context) = (TextFolding.Fold(document.Title), TextFolding.Fold(document.Context));
        for (var i = 0; i < Math.Max(passages.Count, 1); i++) // A caption has no body, but can be found all the same.
        {
            var text = i < passages.Count ? passages[i] : "";
            await db.Database.ExecuteSqlAsync(
                $"""
                INSERT INTO ai.chunks (id, document_id, ordinal, heading, text, words)
                VALUES ({Ids.New()}, {id}, {i}, {heading}, {text},
                    setweight(to_tsvector('english', {title}), 'A') || setweight(to_tsvector('english', {context}), 'B') || to_tsvector('english', {TextFolding.Fold(text)}))
                """, ct).ConfigureAwait(false);
        }
    }

    private sealed record Passage(Guid Id, string Text);

    [LoggerMessage(Level = LogLevel.Information, Message = "Search now uses {Model}; removed {Count} vectors of an earlier model")]
    private partial void LogSwitched(string model, int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The model would not take passage {ChunkId} ({Outcome}); it can be found by words only")]
    private partial void LogRefused(Guid chunkId, AiErrorCategory outcome);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Search vectors are waiting for the local model ({Outcome}); searching by words goes on")]
    private partial void LogUnavailable(AiErrorCategory outcome);
}

/// <summary>
/// Database locks, held to the end of the transaction, that keep deleted text from coming back: without them, an item
/// read just before its deletion could be stored just after it. They also work between several copies of the API.
/// </summary>
internal static class IndexLocks
{
    /// <summary>One transaction, done again from the start if the connection drops, as everywhere else in Atlas.</summary>
    public static Task InTransactionAsync(this AiDbContext db, Func<Task> work, CancellationToken ct) =>
        db.Database.CreateExecutionStrategy().ExecuteAsync(async token =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(token).ConfigureAwait(false);
            await work().ConfigureAwait(false);
            await transaction.CommitAsync(token).ConfigureAwait(false);
        }, ct);

    /// <summary>One item each, always in the same order; and the source itself, shared.</summary>
    public static async Task ForWritingAsync(AiDbContext db, string source, IReadOnlyCollection<Guid> ids, CancellationToken ct)
    {
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock_shared(hashtextextended({"search:" + source}, 0))", ct).ConfigureAwait(false);
        foreach (var id in ids.Order())
        {
            await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({$"search:{source}:{id}"}, 0))", ct).ConfigureAwait(false);
        }
    }

    /// <summary>The whole source, for removing everything of a person.</summary>
    public static Task ForSourceAsync(AiDbContext db, string source, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({"search:" + source}, 0))", ct);
}
