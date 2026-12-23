using Atlas.Modules.Notifications.Domain;
using Atlas.Modules.Notifications.Persistence;
using Atlas.SharedKernel.Contracts;
using Atlas.SharedKernel.Messaging;
using Atlas.SharedKernel.Privacy;
using Atlas.SharedKernel.Results;
using Atlas.SharedKernel.Time;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Modules.Notifications.Features;

public sealed record NotificationResponse(Guid Id, string Kind, string Text, string? Link, DateTimeOffset CreatedAt, bool IsRead);

public sealed record NotificationListResponse(IReadOnlyList<NotificationResponse> Items, int Unread);

internal sealed record ListNotificationsQuery(Guid UserId) : IRequest<NotificationListResponse>;

internal sealed class ListNotificationsHandler(NotificationsDbContext db, IClock clock) : IRequestHandler<ListNotificationsQuery, NotificationListResponse>
{
    public const int PageSize = 30;

    public async Task<Result<NotificationListResponse>> Handle(ListNotificationsQuery request, CancellationToken cancellationToken)
    {
        var oldest = clock.UtcNow.AddDays(-Notification.KeepDays);
        var mine = db.Notifications.AsNoTracking().Where(n => n.UserId == request.UserId && n.CreatedAt >= oldest);
        var items = await mine.OrderByDescending(n => n.CreatedAt).Take(PageSize)
            .Select(n => new NotificationResponse(n.Id, n.Kind, n.Text, n.Link, n.CreatedAt, n.ReadAt != null))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return new NotificationListResponse(items, await mine.CountAsync(n => n.ReadAt == null, cancellationToken).ConfigureAwait(false));
    }
}

/// <summary>Marks everything up to a moment as read, so a line that arrives while the list is open stays unread.</summary>
internal sealed record MarkReadCommand(Guid UserId, DateTimeOffset UpTo) : IRequest<Unit>;

internal sealed class MarkReadHandler(NotificationsDbContext db, ILiveUpdates live, IClock clock) : IRequestHandler<MarkReadCommand, Unit>
{
    public async Task<Result<Unit>> Handle(MarkReadCommand request, CancellationToken cancellationToken)
    {
        var upTo = request.UpTo.ToUniversalTime();
        var changed = await db.Notifications.Where(n => n.UserId == request.UserId && n.ReadAt == null && n.CreatedAt <= upTo)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.ReadAt, clock.UtcNow), cancellationToken).ConfigureAwait(false);
        if (changed > 0)
        {
            await live.SendAsync([request.UserId], Notifier.ChangedEvent, new { }).ConfigureAwait(false);
        }

        return Unit.Value;
    }
}

internal sealed class NotificationsPersonalData(NotificationsDbContext db) : IPersonalDataContributor
{
    public string Section => "notifications";

    public async Task<object> ExportAsync(Guid userId, CancellationToken cancellationToken) =>
        await db.Notifications.AsNoTracking().Where(n => n.UserId == userId).OrderBy(n => n.CreatedAt)
            .Select(n => new { n.Kind, n.Text, n.Link, n.CreatedAt, n.ReadAt })
            .ToListAsync(cancellationToken).ConfigureAwait(false);

    /// <summary>Also the lines about this person in other people's lists: they hold their name.</summary>
    public Task EraseAsync(Guid userId, CancellationToken cancellationToken) =>
        db.Notifications.Where(n => n.UserId == userId || n.ActorId == userId).ExecuteDeleteAsync(cancellationToken);
}
