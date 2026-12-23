using Atlas.AI.Contracts;
using Atlas.Modules.Memories.Domain;
using Atlas.Modules.Memories.Media;
using Atlas.Modules.Memories.Persistence;
using Atlas.SharedKernel.Contracts;
using Atlas.SharedKernel.Privacy;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Modules.Memories.Features;

/// <summary>"Download my data" holds everything written, and an address for each photo and video. Deleting the account deletes all of it.</summary>
internal sealed class MemoriesPersonalData(MemoriesDbContext db, MediaStore store, ISearchIndex index) : IPersonalDataContributor
{
    public string Section => "memories";

    public async Task<object> ExportAsync(Guid userId, CancellationToken cancellationToken)
    {
        var journals = await db.Journals.AsNoTracking().Where(j => j.OwnerId == userId).OrderBy(j => j.CreatedAt).ToListAsync(cancellationToken).ConfigureAwait(false);
        var ids = journals.Select(j => j.Id).ToList();
        var entries = (await db.Entries.AsNoTracking().Where(e => ids.Contains(e.JournalId)).OrderBy(e => e.HappenedOn).ToListAsync(cancellationToken).ConfigureAwait(false)).ToLookup(e => e.JournalId);
        var media = await db.Media.AsNoTracking().Where(m => m.OwnerId == userId).OrderBy(m => m.TakenOn).ToListAsync(cancellationToken).ConfigureAwait(false);
        var albums = await db.Albums.AsNoTracking().Where(a => a.OwnerId == userId)
            .Select(a => new { a.Title, a.TripId, Visibility = a.Visibility.ToString(), a.CreatedAt, MediaIds = db.AlbumItems.Where(i => i.AlbumId == a.Id).Select(i => i.MediaId).ToList() })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return new
        {
            Journals = journals.Select(j => new
            {
                j.Title, j.TripId, Visibility = j.Visibility.ToString(), j.CreatedAt,
                Entries = entries[j.Id].Select(e => new { e.Id, e.Title, e.Body, e.HappenedOn, e.PlaceName, e.CreatedAt, e.UpdatedAt }),
            }),
            PhotosAndVideos = media.Select(m => new
            {
                m.Id, Kind = m.Kind.ToString(), m.TakenOn, m.Caption, m.PlaceName, m.Latitude, m.Longitude, m.TripId, m.EntryId, m.SizeBytes, m.CreatedAt, File = $"/api/v1/media/{m.Id}/file",
            }),
            Albums = albums,
        };
    }

    public async Task EraseAsync(Guid userId, CancellationToken cancellationToken)
    {
        await store.DeleteAllAsync(userId, cancellationToken).ConfigureAwait(false);
        await db.Albums.Where(a => a.OwnerId == userId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        await db.Media.Where(m => m.OwnerId == userId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        await db.Journals.Where(j => j.OwnerId == userId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        // The search index holds copies of the same words. After the originals, so that they can't be copied again.
        await index.RemoveOwnerAsync(EntrySearchSource.SourceName, userId, CancellationToken.None).ConfigureAwait(false);
        await index.RemoveOwnerAsync(MediaSearchSource.SourceName, userId, CancellationToken.None).ConfigureAwait(false);
    }
}

/// <summary>Memories outlive the trip: they belong to the person, not to the plan. They become private, as there is nobody left to share them with.</summary>
internal sealed class MemoriesTripData(MemoriesDbContext db) : ITripDataOwner
{
    public async Task DeleteForTripsAsync(IReadOnlyCollection<Guid> tripIds, CancellationToken cancellationToken)
    {
        await db.Journals.Where(j => j.TripId != null && tripIds.Contains(j.TripId.Value))
            .ExecuteUpdateAsync(s => s.SetProperty(j => j.Visibility, Visibility.Private).SetProperty(j => j.TripId, (Guid?)null), cancellationToken).ConfigureAwait(false);
        await db.Albums.Where(a => a.TripId != null && tripIds.Contains(a.TripId.Value))
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.Visibility, Visibility.Private).SetProperty(a => a.TripId, (Guid?)null), cancellationToken).ConfigureAwait(false);
        await db.Media.Where(m => m.TripId != null && tripIds.Contains(m.TripId.Value)).ExecuteUpdateAsync(s => s.SetProperty(m => m.TripId, (Guid?)null), cancellationToken).ConfigureAwait(false);
    }
}
