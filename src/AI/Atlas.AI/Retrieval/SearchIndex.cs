using Atlas.AI.Contracts;
using Atlas.AI.Persistence;
using Atlas.SharedKernel.Text;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;

namespace Atlas.AI.Retrieval;

/// <summary>
/// Hybrid search: words (PostgreSQL full text) and meaning (vectors) are ranked apart and merged by place. The owner is
/// checked in the database before anything is ranked, so another person's text can never push out, or slip into, a result.
/// </summary>
internal sealed class SearchIndex(AiDbContext db, ChangeQueue queue, EmbeddingSpace space) : ISearchIndex
{
    public const int MaxQueryLength = 500;

    /// <summary>
    /// Cosine distance beyond which a passage is not about the question. Without a limit, a search for something that is
    /// not there would show everything. Measured on the golden set (docs/IMPLEMENTATION_STATUS.md, AI-M7).
    /// </summary>
    public const double MaxDistance = 0.45;

    /// <summary>The same for a loose search. Measured on the catalogue: beyond it nearly everything is unrelated, and before it a little is.</summary>
    public const double MaxLooseDistance = 0.53;

    /// <summary>How much further than the closest passage another may be. It cuts the long tail when something fits really well.</summary>
    public const double MaxGap = 0.08;

    /// <summary>Somebody is waiting: after this, words alone have to do.</summary>
    private static readonly TimeSpan QueryPatience = TimeSpan.FromSeconds(8);

    private const int PerList = 50;

    // Any of the words will do, and those that fit best come first: people ask questions, and no entry has every word of one.
    private const string Words = "NULLIF(replace(plainto_tsquery('english', @text)::text, '&', '|'), '')::tsquery";

    public void Changed(string source, IEnumerable<Guid> ids) => queue.Add(source, ids);

    public Task RemoveAsync(string source, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) => db.InTransactionAsync(async () =>
    {
        await IndexLocks.ForWritingAsync(db, source, ids, cancellationToken).ConfigureAwait(false);
        await db.Documents.Where(d => d.Source == source && ids.Contains(d.ItemId)).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
    }, cancellationToken);

    public Task RemoveOwnerAsync(string source, Guid ownerId, CancellationToken cancellationToken) => db.InTransactionAsync(async () =>
    {
        await IndexLocks.ForSourceAsync(db, source, cancellationToken).ConfigureAwait(false);
        await db.Documents.Where(d => d.Source == source && d.OwnerId == ownerId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
    }, cancellationToken);

    public async Task<SearchHits> SearchAsync(SearchQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var text = query.Text.Trim();
        if (text.Length == 0 || query.Take <= 0)
        {
            return new([], true);
        }

        text = text.Length > MaxQueryLength ? text[..MaxQueryLength] : text;
        var scope = db.Documents.Where(d => query.Sources.Contains(d.Source) && d.OwnerId == query.OwnerId);
        if (!await scope.AnyAsync(cancellationToken).ConfigureAwait(false))
        {
            return new([], true);
        }

        // While vectors are being made anew with another model, the one that knows most of these passages is asked.
        var model = await (from d in scope
                           join c in db.Chunks on d.Id equals c.DocumentId
                           join v in db.Vectors on c.Id equals v.ChunkId
                           group v by v.Model into g
                           orderby g.Count() descending, g.Key
                           select g.Key).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        var vector = model is null ? null : await EmbedAsync(text, model, cancellationToken).ConfigureAwait(false);

        var ranked = await RankAsync(query, TextFolding.Fold(text), model, vector, cancellationToken).ConfigureAwait(false);
        var best = Fusion.Merge(ranked, query.Take);
        return new(await DescribeAsync(best, TextFolding.Fold(text), cancellationToken).ConfigureAwait(false), vector is not null);
    }

    private async Task<float[]?> EmbedAsync(string text, string model, CancellationToken ct)
    {
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(ct);
        patience.CancelAfter(QueryPatience);
        try
        {
            var result = await space.EmbedAsync([text], EmbedPurpose.Query, model, patience.Token).ConfigureAwait(false);
            return result.Value?[0].ToArray();
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return null;
        }
    }

    private Task<List<Ranked>> RankAsync(SearchQuery query, string folded, string? model, float[]? vector, CancellationToken ct) => ReadAsync(
        $"""
        WITH asked AS (SELECT {Words} AS q),
        scope AS MATERIALIZED (
            SELECT c.id, c.document_id,
                   CASE WHEN c.words @@ a.q THEN ts_rank(c.words, a.q, 1) END AS fit,
                   v.embedding <=> @vector::vector AS distance
            FROM ai.documents d
            JOIN ai.chunks c ON c.document_id = d.id
            CROSS JOIN asked a
            LEFT JOIN ai.chunk_vectors v ON v.chunk_id = c.id AND v.model = @model
            WHERE d.source = ANY(@sources) AND {(query.OwnerId is null ? "d.owner_id IS NULL" : "d.owner_id = @owner")}),
        by_words AS (SELECT id, row_number() OVER (ORDER BY fit DESC, id) AS place FROM scope WHERE fit IS NOT NULL ORDER BY place LIMIT {PerList}),
        by_meaning AS (SELECT id, row_number() OVER (ORDER BY distance, id) AS place FROM scope WHERE distance <= LEAST(@max_distance, (SELECT min(distance) FROM scope) + @max_gap) ORDER BY place LIMIT {PerList})
        SELECT s.id, s.document_id, w.place::int, m.place::int
        FROM scope s LEFT JOIN by_words w ON w.id = s.id LEFT JOIN by_meaning m ON m.id = s.id
        WHERE w.id IS NOT NULL OR m.id IS NOT NULL
        """,
        [
            new("text", folded),
            new("vector", NpgsqlDbType.Array | NpgsqlDbType.Real) { Value = (object?)vector ?? DBNull.Value },
            new("model", NpgsqlDbType.Text) { Value = (object?)model ?? DBNull.Value },
            new("sources", NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = query.Sources.ToArray() },
            new("owner", NpgsqlDbType.Uuid) { Value = (object?)query.OwnerId ?? DBNull.Value },
            new("max_distance", query.Loose ? MaxLooseDistance : MaxDistance),
            new("max_gap", MaxGap),
        ],
        r => new Ranked(r.GetGuid(0), r.GetGuid(1), r.IsDBNull(2) ? null : r.GetInt32(2), r.IsDBNull(3) ? null : r.GetInt32(3)), ct);

    private async Task<IReadOnlyList<SearchHit>> DescribeAsync(IReadOnlyList<(Guid ChunkId, Guid DocumentId, double Score)> best, string folded, CancellationToken ct)
    {
        if (best.Count == 0)
        {
            return [];
        }

        var found = (await ReadAsync(
            $"""
            SELECT c.id, d.source, d.item_id,
                   COALESCE(ts_headline('english', c.text, {Words}, 'StartSel="", StopSel="", MaxWords=35, MinWords=20'), left(c.text, 200)), c.text, c.ordinal
            FROM ai.chunks c JOIN ai.documents d ON d.id = c.document_id
            WHERE c.id = ANY(@ids)
            """,
            [new("text", folded), new("ids", best.Select(b => b.ChunkId).ToArray())],
            r => (Id: r.GetGuid(0), Source: r.GetString(1), ItemId: r.GetGuid(2), Passage: Excerpt.Of(r.GetString(3), r.GetString(4), r.GetInt32(5) == 0)), ct).ConfigureAwait(false)).ToDictionary(f => f.Id);

        // One that was deleted between the two questions is simply left out.
        return [.. best.Where(b => found.ContainsKey(b.ChunkId)).Select(b => new SearchHit(found[b.ChunkId].Source, found[b.ChunkId].ItemId, found[b.ChunkId].Passage, b.Score))];
    }

    private async Task<List<T>> ReadAsync<T>(string sql, NpgsqlParameter[] parameters, Func<NpgsqlDataReader, T> read, CancellationToken ct)
    {
        await db.Database.OpenConnectionAsync(ct).ConfigureAwait(false);
        try
        {
#pragma warning disable CA2100 // Built from fixed fragments only; every value is a parameter.
            await using var command = new NpgsqlCommand(sql, (NpgsqlConnection)db.Database.GetDbConnection());
#pragma warning restore CA2100
            command.Parameters.AddRange(parameters);
            await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
            var rows = new List<T>();
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                rows.Add(read(reader));
            }

            return rows;
        }
        finally
        {
            await db.Database.CloseConnectionAsync().ConfigureAwait(false);
        }
    }
}
