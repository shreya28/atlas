using Atlas.Modules.Community.Domain;
using Atlas.Modules.Community.Persistence;
using Atlas.SharedKernel.Contracts;
using Atlas.SharedKernel.Messaging;
using Atlas.SharedKernel.Results;
using Atlas.SharedKernel.Time;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Modules.Community.Features;

/// <summary>People who chose to be found, by name, handle or city, and by travel style.</summary>
internal sealed record FindPeopleQuery(Guid UserId, string? Text, string? Style, string? AfterHandle) : IRequest<PersonPage>;

internal sealed class FindPeopleHandler(CommunityDbContext db, CommunityAccess access, IPublicProfiles profiles) : IRequestHandler<FindPeopleQuery, PersonPage>
{
    private const int PageSize = 24;

    public async Task<Result<PersonPage>> Handle(FindPeopleQuery request, CancellationToken cancellationToken)
    {
        if (request.Text?.Length > 100)
        {
            return CommunityErrors.Invalid("text", "Use up to 100 characters.");
        }

        var found = await profiles.SearchAsync(new(request.Text, string.IsNullOrEmpty(request.Style) ? null : request.Style, string.IsNullOrEmpty(request.AfterHandle) ? null : request.AfterHandle, PageSize + 1), cancellationToken).ConfigureAwait(false);
        var page = found.Take(PageSize).ToList();
        var shown = await access.ShownAsync(page.Select(p => p.Id), request.UserId, cancellationToken).ConfigureAwait(false);
        var people = page.Where(p => p.Id != request.UserId && shown.ContainsKey(p.Id)).ToList();
        return new PersonPage(await PersonMapper.ToResponsesAsync(db, people, request.UserId, cancellationToken).ConfigureAwait(false), found.Count > PageSize ? page[^1].Handle : null);
    }
}

internal static class PersonMapper
{
    public static async Task<IReadOnlyList<PersonResponse>> ToResponsesAsync(CommunityDbContext db, IReadOnlyList<PublicPerson> people, Guid? viewer, CancellationToken ct)
    {
        var ids = people.Select(p => p.Id).ToList();
        HashSet<Guid> followed = viewer is null ? [] : [.. await db.Follows.Where(f => f.FollowerId == viewer && ids.Contains(f.FolloweeId)).Select(f => f.FolloweeId).ToListAsync(ct).ConfigureAwait(false)];
        return [.. people.Select(p => new PersonResponse(p.Id, p.DisplayName, p.Handle, p.Bio, p.HomeCity, p.AvatarUrl, p.TravelStyles, p.Id == viewer, followed.Contains(p.Id)))];
    }
}

internal sealed record GetProfileQuery(string Handle, Guid? ViewerId) : IRequest<ProfileResponse>;

internal sealed class GetProfileHandler(CommunityDbContext db, CommunityAccess access, IPublicProfiles profiles) : IRequestHandler<GetProfileQuery, ProfileResponse>
{
    private static readonly Error NotFound = Error.NotFound("profile.not_found", "There is no public profile with that handle.");

    public async Task<Result<ProfileResponse>> Handle(GetProfileQuery request, CancellationToken cancellationToken)
    {
        var viewer = request.ViewerId;
        if (await profiles.FindByHandleAsync(request.Handle, viewer, cancellationToken).ConfigureAwait(false) is not { } person)
        {
            return NotFound;
        }

        var blocked = await db.Blocks.AnyAsync(b => b.BlockerId == viewer && b.BlockedId == person.Id, cancellationToken).ConfigureAwait(false);
        if (!blocked && !await access.SeesAsync(viewer, person.Id, cancellationToken).ConfigureAwait(false))
        {
            return NotFound;
        }

        var mapped = (await PersonMapper.ToResponsesAsync(db, [person], viewer, cancellationToken).ConfigureAwait(false))[0];
        return new ProfileResponse(
            mapped, person.IsPublic, await db.Follows.AnyAsync(f => f.FollowerId == person.Id && f.FolloweeId == viewer, cancellationToken).ConfigureAwait(false), blocked,
            blocked ? 0 : await access.Posts(viewer).CountAsync(p => p.AuthorId == person.Id, cancellationToken).ConfigureAwait(false),
            await db.Follows.CountAsync(f => f.FolloweeId == person.Id, cancellationToken).ConfigureAwait(false),
            await db.Follows.CountAsync(f => f.FollowerId == person.Id, cancellationToken).ConfigureAwait(false));
    }
}

internal enum Relation
{
    Following,
    Followers,
    Blocked,
}

/// <summary>Your own lists. Nobody can see whom somebody else follows.</summary>
internal sealed record MyPeopleQuery(Guid UserId, Relation Relation) : IRequest<IReadOnlyList<PersonResponse>>;

internal sealed class MyPeopleHandler(CommunityDbContext db, IPublicProfiles profiles, IPeople names) : IRequestHandler<MyPeopleQuery, IReadOnlyList<PersonResponse>>
{
    private const int Max = 500;

    public async Task<Result<IReadOnlyList<PersonResponse>>> Handle(MyPeopleQuery request, CancellationToken cancellationToken)
    {
        var me = request.UserId;
        var ids = await (request.Relation switch
        {
            Relation.Following => db.Follows.Where(f => f.FollowerId == me).OrderByDescending(f => f.CreatedAt).Select(f => f.FolloweeId),
            Relation.Followers => db.Follows.Where(f => f.FolloweeId == me).OrderByDescending(f => f.CreatedAt).Select(f => f.FollowerId),
            _ => db.Blocks.Where(b => b.BlockerId == me).OrderByDescending(b => b.CreatedAt).Select(b => b.BlockedId),
        }).Take(Max).ToListAsync(cancellationToken).ConfigureAwait(false);
        var open = await profiles.FindAsync(ids, me, cancellationToken).ConfigureAwait(false);
        // Someone who made their profile private since is still in the list, by name only, so that they can be taken off it.
        var others = await names.NamesAsync([.. ids.Where(i => !open.ContainsKey(i))], cancellationToken).ConfigureAwait(false);
        return Result<IReadOnlyList<PersonResponse>>.Success(await PersonMapper.ToResponsesAsync(db,
            [.. ids.Select(i => open.GetValueOrDefault(i) ?? (others.TryGetValue(i, out var name) ? new PublicPerson(i, name, null, null, null, null, [], false) : null)).OfType<PublicPerson>()], me, cancellationToken).ConfigureAwait(false));
    }
}

internal sealed record FollowCommand(Guid UserId, Guid PersonId, bool Follow) : IRequest<Unit>;

internal sealed class FollowHandler(CommunityDbContext db, CommunityAccess access, IPublicProfiles profiles, INotifier notifier, IClock clock) : IRequestHandler<FollowCommand, Unit>
{
    private const int MaxFollowing = 2000;

    public async Task<Result<Unit>> Handle(FollowCommand request, CancellationToken cancellationToken)
    {
        var (me, person) = (request.UserId, request.PersonId);
        if (!request.Follow)
        {
            await db.Follows.Where(f => f.FollowerId == me && f.FolloweeId == person).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
            return Unit.Value;
        }

        if (me == person)
        {
            return CommunityErrors.OwnContent;
        }

        if (await access.CheckMemberAsync(me, cancellationToken).ConfigureAwait(false) is { } refused)
        {
            return refused;
        }

        if (!await access.SeesAsync(me, person, cancellationToken).ConfigureAwait(false))
        {
            return CommunityErrors.NotFound;
        }

        if (await db.Follows.CountAsync(f => f.FollowerId == me, cancellationToken).ConfigureAwait(false) >= MaxFollowing)
        {
            return CommunityErrors.TooMany;
        }

        var added = await db.Database.ExecuteSqlAsync($"INSERT INTO community.follows (follower_id, followee_id, created_at) VALUES ({me}, {person}, {clock.UtcNow}) ON CONFLICT DO NOTHING", cancellationToken).ConfigureAwait(false);
        if (added > 0 && (await profiles.FindAsync([me], me, cancellationToken).ConfigureAwait(false)).GetValueOrDefault(me) is { Handle: { } handle } follower)
        {
            await notifier.NotifyAsync([person], new("community.follow", $"{follower.DisplayName} follows you now.", $"/u/{handle}", me, $"follow:{me}"), cancellationToken).ConfigureAwait(false);
        }

        return Unit.Value;
    }
}

internal sealed record RemoveFollowerCommand(Guid UserId, Guid PersonId) : IRequest<Unit>;

internal sealed class RemoveFollowerHandler(CommunityDbContext db) : IRequestHandler<RemoveFollowerCommand, Unit>
{
    public async Task<Result<Unit>> Handle(RemoveFollowerCommand request, CancellationToken cancellationToken)
    {
        await db.Follows.Where(f => f.FollowerId == request.PersonId && f.FolloweeId == request.UserId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        return Unit.Value;
    }
}

internal sealed record BlockCommand(Guid UserId, Guid PersonId, bool Block) : IRequest<Unit>;

internal sealed class BlockHandler(CommunityDbContext db, IPeople people, IClock clock) : IRequestHandler<BlockCommand, Unit>
{
    public async Task<Result<Unit>> Handle(BlockCommand request, CancellationToken cancellationToken)
    {
        var (me, person) = (request.UserId, request.PersonId);
        if (!request.Block)
        {
            await db.Blocks.Where(b => b.BlockerId == me && b.BlockedId == person).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
            return Unit.Value;
        }

        if (me == person)
        {
            return CommunityErrors.OwnContent;
        }

        if (!(await people.NamesAsync([person], cancellationToken).ConfigureAwait(false)).ContainsKey(person))
        {
            return CommunityErrors.NotFound;
        }

        await db.InTransactionAsync(async () =>
        {
            await db.Database.ExecuteSqlAsync($"INSERT INTO community.blocks (blocker_id, blocked_id, created_at) VALUES ({me}, {person}, {clock.UtcNow}) ON CONFLICT DO NOTHING", cancellationToken).ConfigureAwait(false);
            await db.Follows.Where(f => (f.FollowerId == me && f.FolloweeId == person) || (f.FollowerId == person && f.FolloweeId == me)).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
        return Unit.Value;
    }
}
