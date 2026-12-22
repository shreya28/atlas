using Atlas.Modules.Destinations.Persistence;
using Atlas.SharedKernel.Privacy;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Modules.Destinations.Features;

/// <summary>Saved and visited places and collections in "download my data", and removed on account deletion.</summary>
internal sealed class DestinationsPersonalData(DestinationsDbContext db) : IPersonalDataContributor
{
    public string Section => "bucketList";

    public async Task<object> ExportAsync(Guid userId, CancellationToken cancellationToken)
    {
        var saved = await db.SavedPlaces.AsNoTracking().Where(s => s.UserId == userId).OrderBy(s => s.SavedAt)
            .Select(s => new { Place = s.Destination.Name, s.Destination.Slug, s.SavedAt })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var collections = await db.Collections.AsNoTracking().Where(c => c.OwnerId == userId).OrderBy(c => c.CreatedAt)
            .Select(c => new
            {
                c.Name,
                c.Description,
                c.CreatedAt,
                c.UpdatedAt,
                Places = c.Items.OrderBy(i => i.Position).Select(i => new { Place = i.Destination.Name, i.Destination.Slug, i.AddedAt }).ToList(),
            })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var visited = await db.VisitedPlaces.AsNoTracking().Where(v => v.UserId == userId).OrderBy(v => v.MarkedAt)
            .Select(v => new { Place = v.Destination.Name, v.Destination.Slug, v.Year, v.MarkedAt })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return new { SavedPlaces = saved, VisitedPlaces = visited, Collections = collections };
    }

    public async Task EraseAsync(Guid userId, CancellationToken cancellationToken)
    {
        await db.SavedPlaces.Where(s => s.UserId == userId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        await db.VisitedPlaces.Where(v => v.UserId == userId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        await db.Collections.Where(c => c.OwnerId == userId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false); // Items cascade.
    }
}
