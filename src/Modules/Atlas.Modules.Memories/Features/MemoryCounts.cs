using Atlas.Modules.Memories.Persistence;
using Atlas.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Modules.Memories.Features;

/// <summary>Only what the person made themselves; nothing that others share with them.</summary>
internal sealed class MemoryCounts(MemoriesDbContext db) : IMemoryCounts
{
    public async Task<IReadOnlyList<MemoryCount>> ByYearAsync(Guid userId, CancellationToken cancellationToken)
    {
        var entries = await db.Entries.AsNoTracking().Where(e => db.Journals.Any(j => j.Id == e.JournalId && j.OwnerId == userId))
            .GroupBy(e => e.HappenedOn.Year).Select(g => new { Year = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Year, g => g.Count, cancellationToken).ConfigureAwait(false);
        var media = await db.Media.AsNoTracking().Where(m => m.OwnerId == userId)
            .GroupBy(m => m.TakenOn.Year).Select(g => new { Year = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Year, g => g.Count, cancellationToken).ConfigureAwait(false);
        return [.. entries.Keys.Union(media.Keys).Order().Select(y => new MemoryCount(y, entries.GetValueOrDefault(y), media.GetValueOrDefault(y)))];
    }
}
