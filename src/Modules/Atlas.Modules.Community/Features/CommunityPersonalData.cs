using Atlas.Modules.Community.Persistence;
using Atlas.Modules.Community.Photos;
using Atlas.SharedKernel.Privacy;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Modules.Community.Features;

/// <summary>"Download my data" holds what a person wrote, liked, kept, followed, blocked and reported. Deleting the account deletes all of it.</summary>
internal sealed class CommunityPersonalData(CommunityDbContext db, PostPhotoStore store) : IPersonalDataContributor
{
    public string Section => "community";

    public async Task<object> ExportAsync(Guid userId, CancellationToken cancellationToken)
    {
        var posts = await db.Posts.AsNoTracking().Include(p => p.Photos).Where(p => p.AuthorId == userId).OrderBy(p => p.CreatedAt).ToListAsync(cancellationToken).ConfigureAwait(false);
        return new
        {
            Posts = posts.Select(p => new
            {
                p.Id, Kind = p.Kind.ToString(), p.Title, p.Body, Audience = p.Audience.ToString(), p.PlaceName, p.Itinerary, p.CreatedAt, p.PublishedAt, p.EditedAt, p.RemovedAt,
                Photos = p.Photos.OrderBy(x => x.Position).Select(x => new { x.Description, File = $"/api/v1/community/photos/{x.Id}" }),
            }),
            Comments = await db.Comments.Where(c => c.AuthorId == userId).OrderBy(c => c.CreatedAt).Select(c => new { c.PostId, c.Body, c.CreatedAt, c.RemovedAt }).ToListAsync(cancellationToken).ConfigureAwait(false),
            Likes = await db.Likes.Where(l => l.UserId == userId).Select(l => new { l.PostId, l.CreatedAt }).ToListAsync(cancellationToken).ConfigureAwait(false),
            SavedPosts = await db.SavedPosts.Where(s => s.UserId == userId).Select(s => new { s.PostId, s.CreatedAt }).ToListAsync(cancellationToken).ConfigureAwait(false),
            Following = await db.Follows.Where(f => f.FollowerId == userId).Select(f => new { PersonId = f.FolloweeId, f.CreatedAt }).ToListAsync(cancellationToken).ConfigureAwait(false),
            Blocked = await db.Blocks.Where(b => b.BlockerId == userId).Select(b => new { PersonId = b.BlockedId, b.CreatedAt }).ToListAsync(cancellationToken).ConfigureAwait(false),
            Collections = await db.Collections.Where(c => c.OwnerId == userId).OrderBy(c => c.CreatedAt).Select(c => new
            {
                c.Title, c.Description, Audience = c.Audience.ToString(), c.CreatedAt,
                Items = db.CollectionItems.Where(i => i.CollectionId == c.Id).OrderBy(i => i.AddedAt).Select(i => new { i.PlaceName, i.PostId, i.AddedAt }).ToList(),
            }).ToListAsync(cancellationToken).ConfigureAwait(false),
            Reports = await db.Reports.Where(r => r.ReporterId == userId).OrderBy(r => r.CreatedAt)
                .Select(r => new { Subject = r.SubjectType.ToString(), Reason = r.Reason.ToString(), r.Details, r.CreatedAt }).ToListAsync(cancellationToken).ConfigureAwait(false),
            SuspendedSince = await db.Suspensions.Where(s => s.UserId == userId).Select(s => (DateTimeOffset?)s.CreatedAt).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false),
        };
    }

    public async Task EraseAsync(Guid userId, CancellationToken cancellationToken)
    {
        await db.InTransactionAsync(async () =>
        {
            var commented = await db.Comments.Where(c => c.AuthorId == userId).Select(c => c.PostId).Distinct().ToArrayAsync(cancellationToken).ConfigureAwait(false);
            await db.Database.ExecuteSqlAsync($"""
                WITH gone AS (DELETE FROM community.likes WHERE user_id = {userId} RETURNING post_id)
                UPDATE community.posts SET like_count = like_count - 1 WHERE id IN (SELECT post_id FROM gone)
                """, cancellationToken).ConfigureAwait(false);
            await db.Comments.Where(c => c.AuthorId == userId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
            await db.Posts.Where(p => p.AuthorId == userId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
            await db.RecountCommentsAsync(commented, cancellationToken).ConfigureAwait(false);
            await db.SavedPosts.Where(s => s.UserId == userId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
            await db.Follows.Where(f => f.FollowerId == userId || f.FolloweeId == userId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
            await db.Blocks.Where(b => b.BlockerId == userId || b.BlockedId == userId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
            await db.Collections.Where(c => c.OwnerId == userId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
            await db.Reports.Where(r => r.ReporterId == userId || r.SubjectOwnerId == userId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
            await db.Reports.Where(r => r.ResolvedBy == userId).ExecuteUpdateAsync(s => s.SetProperty(r => r.ResolvedBy, (Guid?)null), cancellationToken).ConfigureAwait(false);
            await db.Suspensions.Where(s => s.UserId == userId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
        // After the posts, so that no post is left pointing at a photo that is gone.
        await store.DeleteAllAsync(userId, cancellationToken).ConfigureAwait(false);
    }
}
