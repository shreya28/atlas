using System.Globalization;
using Atlas.Modules.Community.Domain;
using Atlas.Modules.Community.Persistence;
using Atlas.SharedKernel.Contracts;
using Atlas.SharedKernel.Results;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Modules.Community.Features;

internal static class CommunityErrors
{
    public static readonly Error NotFound = Error.NotFound("community.not_found", "That isn’t here any more, or it isn’t shared with you.");
    public static readonly Error Changed = Error.Conflict("community.changed", "This was changed somewhere else. Look at the latest version, then try again.");
    public static readonly Error ProfileNeeded = Error.Conflict("community.profile_needed", "Make your profile public first, so that people can see who is writing.");
    public static readonly Error Suspended = new("community.suspended", "A moderator has paused your account in the community.", ErrorKind.Forbidden);
    public static readonly Error TooMany = Error.Conflict("community.too_many", "You have reached the limit here.");
    public static readonly Error OwnContent = Error.Conflict("community.own", "You can’t do this with something of your own.");

    public static Error Invalid(string field, string message) => Error.Validation(new Dictionary<string, string[]> { [field] = [message] });
}

/// <summary>A place in a list ordered by time and then id.</summary>
internal readonly record struct Cursor(DateTimeOffset At, Guid Id)
{
    public static readonly Cursor Newest = new(new DateTimeOffset(9999, 1, 1, 0, 0, 0, TimeSpan.Zero), Guid.AllBitsSet);
    public static readonly Cursor Oldest = new(DateTimeOffset.UnixEpoch, Guid.Empty);
    public static readonly Error Invalid = CommunityErrors.Invalid("cursor", "Start again from the first page.");

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{At.UtcTicks}_{Id:N}");

    public static bool TryParse(string? text, Cursor start, out Cursor cursor)
    {
        cursor = start;
        if (string.IsNullOrEmpty(text))
        {
            return true;
        }

        var parts = text.Split('_');
        if (parts.Length != 2 || !long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var ticks)
            || ticks < Oldest.At.UtcTicks || ticks > Newest.At.UtcTicks || !Guid.TryParse(parts[1], out var id))
        {
            return false;
        }

        cursor = new(new DateTimeOffset(ticks, TimeSpan.Zero), id);
        return true;
    }
}

/// <summary>
/// The one place that decides who sees whom. Something is shown only while its author has a public profile, is not suspended
/// and neither of the two has blocked the other. That is asked of the profile itself at each reading, so it counts at once.
/// </summary>
internal sealed class CommunityAccess(CommunityDbContext db, IPublicProfiles profiles)
{
    private HashSet<Guid>? hidden;
    private Guid hiddenFor;

    /// <summary>The posts a person may see as far as this module knows. The author must still pass <see cref="ShownAsync"/>.</summary>
    public IQueryable<Post> Posts(Guid? viewer) => viewer is not { } id
        ? db.Posts.Where(p => p.RemovedAt == null && p.Audience == Audience.Public)
        : db.Posts.Where(p => p.AuthorId == id || (p.RemovedAt == null && (p.Audience == Audience.Public
            || (p.Audience == Audience.Followers && db.Follows.Any(f => f.FollowerId == id && f.FolloweeId == p.AuthorId)))));

    public IQueryable<SharedList> Collections(Guid? viewer) => viewer is not { } id
        ? db.Collections.Where(c => c.RemovedAt == null && c.Audience == Audience.Public)
        : db.Collections.Where(c => c.OwnerId == id || (c.RemovedAt == null && (c.Audience == Audience.Public
            || (c.Audience == Audience.Followers && db.Follows.Any(f => f.FollowerId == id && f.FolloweeId == c.OwnerId)))));

    /// <summary>Of these people, those whose things the viewer may see. Always includes the viewer.</summary>
    public async Task<IReadOnlyDictionary<Guid, PublicPerson>> ShownAsync(IEnumerable<Guid> people, Guid? viewer, CancellationToken ct)
    {
        var wanted = people.Distinct().ToList();
        if (wanted.Count == 0)
        {
            return new Dictionary<Guid, PublicPerson>();
        }

        var blocked = await BlockedEitherWayAsync(viewer, ct).ConfigureAwait(false);
        var suspended = await db.Suspensions.Where(s => wanted.Contains(s.UserId) && s.UserId != viewer).Select(s => s.UserId).ToListAsync(ct).ConfigureAwait(false);
        return await profiles.FindAsync([.. wanted.Where(p => !blocked.Contains(p) && !suspended.Contains(p))], viewer, ct).ConfigureAwait(false);
    }

    public async Task<bool> SeesAsync(Guid? viewer, Guid person, CancellationToken ct) => (await ShownAsync([person], viewer, ct).ConfigureAwait(false)).ContainsKey(person);

    public async Task<HashSet<Guid>> BlockedEitherWayAsync(Guid? viewer, CancellationToken ct)
    {
        if (viewer is not { } id)
        {
            return [];
        }

        if (hidden is null || hiddenFor != id)
        {
            hidden = [.. await db.Blocks.Where(b => b.BlockerId == id || b.BlockedId == id).Select(b => b.BlockerId == id ? b.BlockedId : b.BlockerId).ToListAsync(ct).ConfigureAwait(false)];
            hiddenFor = id;
        }

        return hidden;
    }

    /// <summary>A post the viewer may see now, or null.</summary>
    public async Task<Post?> FindPostAsync(Guid postId, Guid? viewer, CancellationToken ct)
    {
        var post = await Posts(viewer).AsNoTracking().Include(p => p.Photos).SingleOrDefaultAsync(p => p.Id == postId, ct).ConfigureAwait(false);
        return post is not null && await SeesAsync(viewer, post.AuthorId, ct).ConfigureAwait(false) ? post : null;
    }

    /// <summary>Whether somebody may write, follow or share: with a public profile, and not while suspended.</summary>
    public async Task<Error?> CheckMemberAsync(Guid userId, CancellationToken ct)
    {
        if (await db.Suspensions.AnyAsync(s => s.UserId == userId, ct).ConfigureAwait(false))
        {
            return CommunityErrors.Suspended;
        }

        return (await profiles.FindAsync([userId], userId, ct).ConfigureAwait(false)).GetValueOrDefault(userId) is { IsPublic: true } ? null : CommunityErrors.ProfileNeeded;
    }

    public static AuthorTag Tag(PublicPerson person) => new(person.Id, person.DisplayName, person.Handle, person.AvatarUrl);
}
