namespace Atlas.AI.Contracts;

/// <summary>One thing that can be found. <paramref name="Stamp"/> changes whenever its text does.</summary>
/// <param name="OwnerId">Whose it is. Null means published: anyone may find it.</param>
/// <param name="Title">Counts most in a word search.</param>
/// <param name="Context">Where, when and what kind, in words: "Jaipur. 14 March 2026."</param>
/// <param name="Text">The body. Long texts are split into passages.</param>
public sealed record SearchDocument(Guid Id, Guid? OwnerId, string Stamp, string Title, string Context, string Text);

public sealed record SearchStamp(Guid Id, string Stamp);

/// <summary>
/// A module's things that can be searched. The index reads them from here, so the module stays the only owner of its
/// data and the index can always be rebuilt from it.
/// </summary>
public interface ISearchSource
{
    /// <summary>A short, fixed name, for example "journal".</summary>
    string Name { get; }

    /// <summary>Every item, in order of id, starting after <paramref name="after"/>.</summary>
    Task<IReadOnlyList<SearchStamp>> StampsAsync(Guid? after, int take, CancellationToken cancellationToken);

    /// <summary>The items that still exist. One that is missing from the answer is removed from the index.</summary>
    Task<IReadOnlyList<SearchDocument>> LoadAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);
}

/// <param name="OwnerId">Finds only this person's things. Null finds only published things, never anybody's own.</param>
/// <param name="Loose">Also returns things that fit less well, for suggestions that are shown as such.</param>
public sealed record SearchQuery(string Text, IReadOnlyList<string> Sources, Guid? OwnerId, int Take, bool Loose = false);

/// <param name="Passage">The part of the text that fits best, about 35 words.</param>
public sealed record SearchHit(string Source, Guid Id, string Passage, double Score);

/// <param name="ByMeaning">False when only words could be compared, because the local model did not answer.</param>
public sealed record SearchHits(IReadOnlyList<SearchHit> Hits, bool ByMeaning);

/// <summary>
/// Search by words and by meaning (docs/AI_ARCHITECTURE.md §7). Everything in it, and everything typed into it, is
/// treated as private: only a local model sees it.
/// </summary>
public interface ISearchIndex
{
    /// <summary>Says that items are new, edited or gone. Returns at once; the index follows within moments.</summary>
    void Changed(string source, IEnumerable<Guid> ids);

    /// <summary>Forgets items now. Call it after deleting them. Not with the request's own token: it should finish even when the browser has gone.</summary>
    Task RemoveAsync(string source, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    /// <summary>Forgets everything of one person in a source. Call it after erasing their data.</summary>
    Task RemoveOwnerAsync(string source, Guid ownerId, CancellationToken cancellationToken);

    Task<SearchHits> SearchAsync(SearchQuery query, CancellationToken cancellationToken);
}
