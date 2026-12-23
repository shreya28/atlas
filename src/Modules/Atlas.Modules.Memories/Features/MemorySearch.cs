using System.Globalization;
using Atlas.AI.Contracts;
using Atlas.Modules.Memories.Domain;
using Atlas.Modules.Memories.Persistence;
using Atlas.SharedKernel.Messaging;
using Atlas.SharedKernel.Results;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Modules.Memories.Features;

/// <summary>Journal entries, for the search index: what was written, where, when and in which journal.</summary>
internal sealed class EntrySearchSource(MemoriesDbContext db) : ISearchSource
{
    public const string SourceName = "journal";

    public string Name => SourceName;

    public async Task<IReadOnlyList<SearchStamp>> StampsAsync(Guid? after, int take, CancellationToken cancellationToken) =>
        [.. (await Read(db.Entries.Where(e => after == null || e.Id.CompareTo(after.Value) > 0).OrderBy(e => e.Id).Take(take))
            .Select(x => new { x.Entry.Id, Entry = x.Entry.UpdatedAt, Journal = x.Journal.UpdatedAt }).OrderBy(x => x.Id).ToListAsync(cancellationToken).ConfigureAwait(false))
            .Select(x => new SearchStamp(x.Id, Stamp(x.Entry, x.Journal)))];

    public async Task<IReadOnlyList<SearchDocument>> LoadAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        [.. (await Read(db.Entries.Where(e => ids.Contains(e.Id))).ToListAsync(cancellationToken).ConfigureAwait(false)).Select(x => new SearchDocument(
            x.Entry.Id, x.Journal.OwnerId, Stamp(x.Entry.UpdatedAt, x.Journal.UpdatedAt),
            x.Entry.Title ?? "", MemoryText.Context(x.Entry.PlaceName, x.Entry.HappenedOn, x.Journal.Title), x.Entry.Body))];

    // The journal's title is part of the text, so renaming the journal must count as a change too.
    private static string Stamp(DateTimeOffset entry, DateTimeOffset journal) => string.Create(CultureInfo.InvariantCulture, $"{entry.UtcTicks}-{journal.UtcTicks}");

    private IQueryable<EntryRow> Read(IQueryable<JournalEntry> entries) =>
        entries.AsNoTracking().Join(db.Journals, e => e.JournalId, j => j.Id, (e, j) => new EntryRow { Entry = e, Journal = j });

    private sealed class EntryRow
    {
        public required JournalEntry Entry { get; init; }

        public required Journal Journal { get; init; }
    }
}

/// <summary>Photos and videos that have words: a caption or a place. The pictures themselves are not looked at.</summary>
internal sealed class MediaSearchSource(MemoriesDbContext db) : ISearchSource
{
    public const string SourceName = "media";

    public string Name => SourceName;

    public async Task<IReadOnlyList<SearchStamp>> StampsAsync(Guid? after, int take, CancellationToken cancellationToken) =>
        [.. (await WithWords().Where(m => after == null || m.Id.CompareTo(after.Value) > 0).OrderBy(m => m.Id).Take(take)
            .Select(m => new { m.Id, m.UpdatedAt }).ToListAsync(cancellationToken).ConfigureAwait(false)).Select(m => new SearchStamp(m.Id, Stamp(m.UpdatedAt)))];

    public async Task<IReadOnlyList<SearchDocument>> LoadAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        [.. (await WithWords().Where(m => ids.Contains(m.Id)).ToListAsync(cancellationToken).ConfigureAwait(false))
            .Select(m => new SearchDocument(m.Id, m.OwnerId, Stamp(m.UpdatedAt), m.Caption ?? "", MemoryText.Context(m.PlaceName, m.TakenOn, null), ""))];

    private static string Stamp(DateTimeOffset at) => at.UtcTicks.ToString(CultureInfo.InvariantCulture);

    private IQueryable<MediaItem> WithWords() => db.Media.AsNoTracking().Where(m => m.Caption != null || m.PlaceName != null);
}

internal static class MemoryText
{
    /// <summary>"Jaipur. 14 March 2026. Rajasthan with Amma." The month in words lets "that week in March" find it.</summary>
    public static string Context(string? place, DateOnly date, string? journal) =>
        string.Join(' ', new[] { place, date.ToString("d MMMM yyyy", CultureInfo.InvariantCulture), journal }.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p + "."));
}

/// <summary>Finds one's own memories. Things that others shared are not searched: who may see them can change at any moment.</summary>
internal sealed record SearchMemoriesQuery(Guid UserId, string Text) : IRequest<MemorySearchResponse>;

internal sealed class SearchMemoriesValidator : AbstractValidator<SearchMemoriesQuery>
{
    public const int MaxLength = 200;

    public SearchMemoriesValidator() =>
        RuleFor(x => x.Text).Must(t => !string.IsNullOrWhiteSpace(t)).WithMessage("Type what you want to find.")
            .MaximumLength(MaxLength).WithMessage($"Use up to {MaxLength} characters.").OverridePropertyName("text");
}

internal sealed class SearchMemoriesHandler(MemoriesDbContext db, ISearchIndex index) : IRequestHandler<SearchMemoriesQuery, MemorySearchResponse>
{
    private const int MaxResults = 30;

    public async Task<Result<MemorySearchResponse>> Handle(SearchMemoriesQuery request, CancellationToken cancellationToken)
    {
        var found = await index.SearchAsync(new(request.Text, [EntrySearchSource.SourceName, MediaSearchSource.SourceName], request.UserId, MaxResults), cancellationToken).ConfigureAwait(false);
        var ids = found.Hits.Select(h => h.Id).ToList();

        // Read again from the memories themselves, and only one's own: the index decides the order, never what may be seen.
        var media = await db.Media.AsNoTracking().Where(m => ids.Contains(m.Id) && m.OwnerId == request.UserId).ToDictionaryAsync(m => m.Id, cancellationToken).ConfigureAwait(false);
        var entries = await db.Entries.AsNoTracking().Where(e => ids.Contains(e.Id))
            .Join(db.Journals.Where(j => j.OwnerId == request.UserId), e => e.JournalId, j => j.Id, (e, j) => new { e.Id, e.JournalId, JournalTitle = j.Title, e.Title, e.PlaceName, e.HappenedOn })
            .ToDictionaryAsync(e => e.Id, cancellationToken).ConfigureAwait(false);
        return new MemorySearchResponse(
            [.. found.Hits.Select(h =>
                entries.TryGetValue(h.Id, out var e) ? new TimelineItem(e.HappenedOn, null, new(e.Id, e.JournalId, e.JournalTitle, e.Title, h.Passage, e.PlaceName))
                : media.TryGetValue(h.Id, out var m) ? new TimelineItem(m.TakenOn, MemoryAccess.ToResponse(m, request.UserId), null) : null).OfType<TimelineItem>()],
            found.ByMeaning);
    }
}
