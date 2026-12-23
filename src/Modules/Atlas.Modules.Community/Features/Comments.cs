using Atlas.Modules.Community.Domain;
using Atlas.Modules.Community.Persistence;
using Atlas.SharedKernel.Contracts;
using Atlas.SharedKernel.Domain;
using Atlas.SharedKernel.Messaging;
using Atlas.SharedKernel.Results;
using Atlas.SharedKernel.Time;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Modules.Community.Features;

internal static class CommentCounts
{
    /// <summary>
    /// Counts the comments of some posts again. Call it in the transaction that changed them. The posts are locked first, in
    /// one order, so that two changes at once are counted one after the other and none is missed.
    /// </summary>
    public static async Task RecountCommentsAsync(this CommunityDbContext db, Guid[] posts, CancellationToken ct)
    {
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM community.posts WHERE id = ANY({posts}) ORDER BY id FOR UPDATE", ct).ConfigureAwait(false);
        await db.Database.ExecuteSqlAsync($"""
            UPDATE community.posts p SET comment_count = (
                SELECT count(*) FROM community.comments c LEFT JOIN community.comments first ON first.id = c.parent_id
                WHERE c.post_id = p.id AND c.removed_at IS NULL AND first.removed_at IS NULL)
            WHERE p.id = ANY({posts})
            """, ct).ConfigureAwait(false);
    }

    public static async Task InTransactionAsync(this CommunityDbContext db, Func<Task> work, CancellationToken ct) =>
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
            await work().ConfigureAwait(false);
            await transaction.CommitAsync(ct).ConfigureAwait(false);
        }).ConfigureAwait(false);
}

/// <summary>Oldest first, thirty at a time, each with its answers.</summary>
internal sealed record ListCommentsQuery(Guid PostId, Guid? ViewerId, string? Cursor) : IRequest<CommentPage>;

internal sealed class ListCommentsHandler(CommunityDbContext db, CommunityAccess access) : IRequestHandler<ListCommentsQuery, CommentPage>
{
    private const int PageSize = 30;
    private const int MaxReplies = 1000;

    public async Task<Result<CommentPage>> Handle(ListCommentsQuery request, CancellationToken cancellationToken)
    {
        if (!Cursor.TryParse(request.Cursor, Cursor.Oldest, out var from))
        {
            return Cursor.Invalid;
        }

        if (await access.FindPostAsync(request.PostId, request.ViewerId, cancellationToken).ConfigureAwait(false) is not { } post)
        {
            return CommunityErrors.NotFound;
        }

        var visible = db.Comments.AsNoTracking().Where(c => c.PostId == post.Id && c.RemovedAt == null);
        var page = await visible.Where(c => c.ParentId == null && EF.Functions.GreaterThan(ValueTuple.Create(c.CreatedAt, c.Id), ValueTuple.Create(from.At, from.Id)))
            .OrderBy(c => c.CreatedAt).ThenBy(c => c.Id).Take(PageSize + 1).ToListAsync(cancellationToken).ConfigureAwait(false);
        var first = page.Take(PageSize).ToList();
        var ids = first.Select(c => c.Id).ToList();
        var replies = await visible.Where(c => c.ParentId != null && ids.Contains(c.ParentId.Value)).OrderBy(c => c.CreatedAt).ThenBy(c => c.Id).Take(MaxReplies).ToListAsync(cancellationToken).ConfigureAwait(false);
        var people = await access.ShownAsync(first.Concat(replies).Select(c => c.AuthorId), request.ViewerId, cancellationToken).ConfigureAwait(false);
        var answers = replies.Where(c => people.ContainsKey(c.AuthorId)).ToLookup(c => c.ParentId);

        CommentResponse Response(Comment c) => new(
            c.Id, CommunityAccess.Tag(people[c.AuthorId]), c.Body, c.CreatedAt, c.AuthorId == request.ViewerId,
            request.ViewerId is { } me && (c.AuthorId == me || post.AuthorId == me), [.. answers[c.Id].Select(Response)]);

        return new CommentPage(
            [.. first.Where(c => people.ContainsKey(c.AuthorId)).Select(Response)],
            page.Count > PageSize ? new Cursor(first[^1].CreatedAt, first[^1].Id).ToString() : null);
    }
}

internal sealed record AddCommentCommand(Guid UserId, Guid PostId, AddCommentRequest Body) : IRequest<SavedResponse>;

internal sealed class AddCommentValidator : AbstractValidator<AddCommentCommand>
{
    public AddCommentValidator() => RuleFor(x => x.Body.Body).Must(b => !string.IsNullOrWhiteSpace(b)).WithMessage("Write something first.")
        .MaximumLength(Comment.MaxBody).WithMessage($"Use up to {Comment.MaxBody} characters.");
}

internal sealed class AddCommentHandler(CommunityDbContext db, CommunityAccess access, IPeople people, INotifier notifier, IClock clock) : IRequestHandler<AddCommentCommand, SavedResponse>
{
    public async Task<Result<SavedResponse>> Handle(AddCommentCommand request, CancellationToken cancellationToken)
    {
        if (await access.CheckMemberAsync(request.UserId, cancellationToken).ConfigureAwait(false) is { } refused)
        {
            return refused;
        }

        if (await access.FindPostAsync(request.PostId, request.UserId, cancellationToken).ConfigureAwait(false) is not { RemovedAt: null } post)
        {
            return CommunityErrors.NotFound;
        }

        if (post.CommentCount >= Comment.MaxPerPost)
        {
            return CommunityErrors.TooMany;
        }

        Comment? answered = null;
        if (request.Body.ParentId is { } parent)
        {
            answered = await db.Comments.AsNoTracking().SingleOrDefaultAsync(c => c.Id == parent && c.PostId == post.Id && c.RemovedAt == null, cancellationToken).ConfigureAwait(false);
            if (answered is null || !await access.SeesAsync(request.UserId, answered.AuthorId, cancellationToken).ConfigureAwait(false))
            {
                return CommunityErrors.NotFound;
            }
        }

        var id = Ids.New();
        await db.InTransactionAsync(async () =>
        {
            db.ChangeTracker.Clear();
            db.Comments.Add(new(id) { PostId = post.Id, AuthorId = request.UserId, ParentId = answered?.ParentId ?? answered?.Id, Body = request.Body.Body.Trim(), CreatedAt = clock.UtcNow });
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await db.RecountCommentsAsync([post.Id], cancellationToken).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);

        // The words of the comment are not in the notice: they may be deleted a minute later.
        var name = (await people.NamesAsync([request.UserId], cancellationToken).ConfigureAwait(false)).GetValueOrDefault(request.UserId) ?? "Someone";
        var link = $"/posts/{post.Id}";
        if (answered is not null && answered.AuthorId != request.UserId)
        {
            await notifier.NotifyAsync([answered.AuthorId], new("community.reply", $"{name} replied to your comment.", link, request.UserId, $"reply:{post.Id}:{request.UserId}"), cancellationToken).ConfigureAwait(false);
        }

        if (post.AuthorId != request.UserId && post.AuthorId != answered?.AuthorId)
        {
            await notifier.NotifyAsync([post.AuthorId], new("community.comment", post.Title is { } title ? $"{name} commented on “{title}”." : $"{name} commented on your post.", link, request.UserId, $"comment:{post.Id}:{request.UserId}"), cancellationToken).ConfigureAwait(false);
        }

        return new SavedResponse(id);
    }
}

internal sealed record DeleteCommentCommand(Guid UserId, Guid CommentId) : IRequest<Unit>;

/// <summary>By whoever wrote the comment, or whoever wrote the post. Its answers go with it.</summary>
internal sealed class DeleteCommentHandler(CommunityDbContext db) : IRequestHandler<DeleteCommentCommand, Unit>
{
    public async Task<Result<Unit>> Handle(DeleteCommentCommand request, CancellationToken cancellationToken)
    {
        var allowed = db.Comments.Where(c => c.Id == request.CommentId && (c.AuthorId == request.UserId || db.Posts.Any(p => p.Id == c.PostId && p.AuthorId == request.UserId)));
        if (await allowed.Select(c => (Guid?)c.PostId).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false) is not { } post)
        {
            return CommunityErrors.NotFound;
        }

        await db.InTransactionAsync(async () =>
        {
            await allowed.ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
            await db.RecountCommentsAsync([post], cancellationToken).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
        return Unit.Value;
    }
}
