using Atlas.Modules.Community.Domain;
using Atlas.Modules.Community.Persistence;
using Atlas.SharedKernel.Auditing;
using Atlas.SharedKernel.Contracts;
using Atlas.SharedKernel.Domain;
using Atlas.SharedKernel.Messaging;
using Atlas.SharedKernel.Results;
using Atlas.SharedKernel.Time;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Atlas.Modules.Community.Features;

internal sealed record ReportCommand(Guid UserId, ReportRequest Body) : IRequest<Unit>;

internal sealed class ReportValidator : AbstractValidator<ReportCommand>
{
    public ReportValidator()
    {
        RuleFor(x => x.Body.Subject).IsEnumName(typeof(SubjectType), caseSensitive: false).WithMessage("Choose what to report.");
        RuleFor(x => x.Body.Reason).IsEnumName(typeof(ReportReason), caseSensitive: false).WithMessage("Choose what is wrong.");
        RuleFor(x => x.Body.Details).MaximumLength(Report.MaxDetails).WithMessage($"Use up to {Report.MaxDetails} characters.")
            .Must(d => !string.IsNullOrWhiteSpace(d)).When(x => string.Equals(x.Body.Reason, nameof(ReportReason.Other), StringComparison.OrdinalIgnoreCase), ApplyConditionTo.CurrentValidator).WithMessage("Tell us what is wrong.");
    }
}

/// <summary>Anyone signed in can report what they can see. Reporting the same thing again while it is being looked at adds nothing.</summary>
internal sealed class ReportHandler(CommunityDbContext db, CommunityAccess access, IClock clock) : IRequestHandler<ReportCommand, Unit>
{
    public async Task<Result<Unit>> Handle(ReportCommand request, CancellationToken cancellationToken)
    {
        var type = Enum.Parse<SubjectType>(request.Body.Subject, ignoreCase: true);
        if (await OwnerAsync(type, request.Body.Id, request.UserId, cancellationToken).ConfigureAwait(false) is not { } owner)
        {
            return CommunityErrors.NotFound;
        }

        if (owner == request.UserId)
        {
            return CommunityErrors.OwnContent;
        }

        db.Reports.Add(new(Ids.New())
        {
            ReporterId = request.UserId,
            SubjectType = type,
            SubjectId = request.Body.Id,
            SubjectOwnerId = owner,
            Reason = Enum.Parse<ReportReason>(request.Body.Reason, ignoreCase: true),
            Details = string.IsNullOrWhiteSpace(request.Body.Details) ? null : request.Body.Details.Trim(),
            CreatedAt = clock.UtcNow,
        });
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Already reported by this person and still open.
        }

        return Unit.Value;
    }

    private async Task<Guid?> OwnerAsync(SubjectType type, Guid id, Guid reporter, CancellationToken ct)
    {
        switch (type)
        {
            case SubjectType.Post:
                return (await access.FindPostAsync(id, reporter, ct).ConfigureAwait(false))?.AuthorId;
            case SubjectType.Comment:
                var comment = await db.Comments.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id && c.RemovedAt == null, ct).ConfigureAwait(false);
                return comment is not null && await access.FindPostAsync(comment.PostId, reporter, ct).ConfigureAwait(false) is not null
                    && await access.SeesAsync(reporter, comment.AuthorId, ct).ConfigureAwait(false) ? comment.AuthorId : null;
            case SubjectType.Collection:
                var owner = await access.Collections(reporter).Where(c => c.Id == id).Select(c => (Guid?)c.OwnerId).SingleOrDefaultAsync(ct).ConfigureAwait(false);
                return owner is { } o && await access.SeesAsync(reporter, o, ct).ConfigureAwait(false) ? o : null;
            default:
                return await access.SeesAsync(reporter, id, ct).ConfigureAwait(false) ? id : null;
        }
    }
}

/// <summary>What was reported, longest waiting first; or, with <paramref name="Decided"/>, what was decided last.</summary>
internal sealed record ListReportsQuery(bool Decided) : IRequest<IReadOnlyList<ReportedItem>>;

internal sealed class ListReportsHandler(CommunityDbContext db, IPublicProfiles profiles, IPeople people) : IRequestHandler<ListReportsQuery, IReadOnlyList<ReportedItem>>
{
    private const int Max = 50;

    public async Task<Result<IReadOnlyList<ReportedItem>>> Handle(ListReportsQuery request, CancellationToken cancellationToken)
    {
        var groups = db.Reports.Where(r => request.Decided ? r.Status != ReportStatus.Open : r.Status == ReportStatus.Open)
            .GroupBy(r => new { r.SubjectType, r.SubjectId, r.SubjectOwnerId })
            .Select(g => new { g.Key.SubjectType, g.Key.SubjectId, g.Key.SubjectOwnerId, First = g.Min(r => r.CreatedAt), Decided = g.Max(r => r.ResolvedAt) });
        var subjects = await (request.Decided ? groups.OrderByDescending(g => g.Decided) : groups.OrderBy(g => g.First)).Take(Max).ToListAsync(cancellationToken).ConfigureAwait(false);
        var ids = subjects.Select(s => s.SubjectId).ToList();
        var owners = subjects.Select(s => s.SubjectOwnerId).Distinct().ToList();
        var reports = (await db.Reports.AsNoTracking().Where(r => ids.Contains(r.SubjectId) && (request.Decided ? r.Status != ReportStatus.Open : r.Status == ReportStatus.Open))
            .OrderBy(r => r.CreatedAt).ToListAsync(cancellationToken).ConfigureAwait(false)).ToLookup(r => (r.SubjectType, r.SubjectId));
        var posts = await db.Posts.AsNoTracking().Include(p => p.Photos).Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, cancellationToken).ConfigureAwait(false);
        var comments = await db.Comments.AsNoTracking().Where(c => ids.Contains(c.Id)).ToDictionaryAsync(c => c.Id, cancellationToken).ConfigureAwait(false);
        var collections = await db.Collections.AsNoTracking().Where(c => ids.Contains(c.Id)).ToDictionaryAsync(c => c.Id, cancellationToken).ConfigureAwait(false);
        var open = await profiles.FindAsync(owners, null, cancellationToken).ConfigureAwait(false);
        var names = await people.NamesAsync(owners, cancellationToken).ConfigureAwait(false);
        var suspended = await db.Suspensions.Where(s => owners.Contains(s.UserId)).Select(s => s.UserId).ToListAsync(cancellationToken).ConfigureAwait(false);

        return subjects.Select(s =>
        {
            var about = reports[(s.SubjectType, s.SubjectId)].ToList();
            var (post, comment, collection) = (posts.GetValueOrDefault(s.SubjectId), comments.GetValueOrDefault(s.SubjectId), collections.GetValueOrDefault(s.SubjectId));
            var person = open.GetValueOrDefault(s.SubjectOwnerId);
            return new ReportedItem(
                PostReader.Name(s.SubjectType), s.SubjectId, s.SubjectOwnerId, names.GetValueOrDefault(s.SubjectOwnerId) ?? "Someone", person?.Handle, suspended.Contains(s.SubjectOwnerId),
                (post?.RemovedAt ?? comment?.RemovedAt ?? collection?.RemovedAt) is not null,
                s.SubjectType == SubjectType.Profile ? names.ContainsKey(s.SubjectOwnerId) : post is not null || comment is not null || collection is not null,
                post?.Id ?? comment?.PostId, post?.Title ?? collection?.Title ?? (s.SubjectType == SubjectType.Profile ? person?.DisplayName : null),
                post is null ? comment?.Body ?? collection?.Description ?? (s.SubjectType == SubjectType.Profile ? person?.Bio : null) : Text(post),
                post is null ? [] : [.. post.Photos.OrderBy(p => p.Position).Select(PostReader.ToResponse)],
                [.. about.Select(r => PostReader.Name(r.Reason)).Distinct()], [.. about.Select(r => r.Details).OfType<string>()], about.Count, s.First, s.Decided);
        }).ToList();
    }

    /// <summary>The whole text, with the days of an itinerary: a moderator decides on what was posted, not on a summary of it.</summary>
    private static string Text(Post post) => string.Join('\n', new[] { post.Body }
        .Concat(post.Itinerary?.Days.SelectMany((d, i) => d.Items.Select(x => $"Day {i + 1}: {x.Title}{(x.Place is null ? "" : $" ({x.Place})")}").Prepend(d.Title is null ? "" : $"Day {i + 1}: {d.Title}")) ?? [])
        .Where(line => line.Length > 0));
}

internal enum Decision
{
    /// <summary>Nothing wrong with it.</summary>
    Dismiss,

    /// <summary>Hide it from everyone but its author.</summary>
    Remove,

    /// <summary>Undo a removal.</summary>
    Restore,

    /// <summary>Stop its author from taking part, and hide what they shared.</summary>
    Suspend,

    /// <summary>End a suspension.</summary>
    Reinstate,
}

internal sealed record DecideCommand(Guid ModeratorId, DecisionRequest Body) : IRequest<Unit>;

internal sealed class DecideValidator : AbstractValidator<DecideCommand>
{
    public DecideValidator()
    {
        RuleFor(x => x.Body.Subject).IsEnumName(typeof(SubjectType), caseSensitive: false).WithMessage("Choose what this is about.");
        RuleFor(x => x.Body.Decision).IsEnumName(typeof(Decision), caseSensitive: false).WithMessage("Choose a decision.");
    }
}

/// <summary>Only on something that was reported, and never on anything of the moderator's own. Every decision is in the audit log.</summary>
internal sealed class DecideHandler(CommunityDbContext db, INotifier notifier, IAuditTrail audit, IClock clock) : IRequestHandler<DecideCommand, Unit>
{
    public async Task<Result<Unit>> Handle(DecideCommand request, CancellationToken cancellationToken)
    {
        var type = Enum.Parse<SubjectType>(request.Body.Subject, ignoreCase: true);
        var decision = Enum.Parse<Decision>(request.Body.Decision, ignoreCase: true);
        var id = request.Body.Id;
        var about = db.Reports.Where(r => r.SubjectType == type && r.SubjectId == id);
        if (await about.Select(r => (Guid?)r.SubjectOwnerId).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false) is not { } owner)
        {
            return CommunityErrors.NotFound;
        }

        if (owner == request.ModeratorId)
        {
            return Error.Conflict("community.moderate_own", "Somebody else has to decide this: it is about you.");
        }

        var now = clock.UtcNow;
        var changed = 0;
        await db.InTransactionAsync(async () =>
        {
            changed = decision switch
            {
                Decision.Remove => await SetRemovedAsync(type, id, now, cancellationToken).ConfigureAwait(false),
                Decision.Restore => await SetRemovedAsync(type, id, null, cancellationToken).ConfigureAwait(false),
                Decision.Suspend => await db.Database.ExecuteSqlAsync($"INSERT INTO community.suspensions (user_id, moderator_id, created_at) VALUES ({owner}, {request.ModeratorId}, {now}) ON CONFLICT DO NOTHING", cancellationToken).ConfigureAwait(false),
                Decision.Reinstate => await db.Suspensions.Where(s => s.UserId == owner).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false),
                _ => 0,
            };
            var status = decision is Decision.Remove or Decision.Suspend ? ReportStatus.Upheld : ReportStatus.Dismissed;
            await about.Where(r => r.Status == ReportStatus.Open)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, status).SetProperty(r => r.ResolvedBy, request.ModeratorId).SetProperty(r => r.ResolvedAt, now), cancellationToken).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);

        var what = type.ToString().ToLowerInvariant();
        await audit.RecordAsync($"community.{PostReader.Name(decision)}", request.ModeratorId, $"community.{what}", id.ToString(), new { OwnerId = owner }, cancellationToken).ConfigureAwait(false);
        if (changed > 0 && Told(decision, what) is { } text)
        {
            var link = type == SubjectType.Post ? $"/posts/{id}" : type == SubjectType.Collection ? $"/collections/{id}" : "/feed";
            await notifier.NotifyAsync([owner], new("community.moderation", text, link, null), cancellationToken).ConfigureAwait(false);
        }

        return Unit.Value;
    }

    private static string? Told(Decision decision, string what) => decision switch
    {
        Decision.Remove => $"A moderator removed your {what}. Others can’t see it any more.",
        Decision.Restore => $"A moderator restored your {what}.",
        Decision.Suspend => "A moderator paused your account in the community. Others can’t see what you shared for now.",
        Decision.Reinstate => "You can take part in the community again.",
        _ => null,
    };

    private async Task<int> SetRemovedAsync(SubjectType type, Guid id, DateTimeOffset? at, CancellationToken ct)
    {
        switch (type)
        {
            case SubjectType.Post:
                return await db.Posts.Where(p => p.Id == id && (p.RemovedAt == null) == (at != null)).ExecuteUpdateAsync(s => s.SetProperty(p => p.RemovedAt, at), ct).ConfigureAwait(false);
            case SubjectType.Collection:
                return await db.Collections.Where(c => c.Id == id && (c.RemovedAt == null) == (at != null)).ExecuteUpdateAsync(s => s.SetProperty(c => c.RemovedAt, at), ct).ConfigureAwait(false);
            case SubjectType.Comment:
                var changed = await db.Comments.Where(c => c.Id == id && (c.RemovedAt == null) == (at != null)).ExecuteUpdateAsync(s => s.SetProperty(c => c.RemovedAt, at), ct).ConfigureAwait(false);
                await db.RecountCommentsAsync(await db.Comments.Where(c => c.Id == id).Select(c => c.PostId).ToArrayAsync(ct).ConfigureAwait(false), ct).ConfigureAwait(false);
                return changed;
            default:
                return 0;
        }
    }
}
