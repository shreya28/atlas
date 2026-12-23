using Atlas.Modules.Notifications.Domain;
using Atlas.Modules.Notifications.Persistence;
using Atlas.SharedKernel.Contracts;
using Atlas.SharedKernel.Domain;
using Atlas.SharedKernel.Time;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Atlas.Modules.Notifications.Features;

internal sealed partial class Notifier(NotificationsDbContext db, ILiveUpdates live, IClock clock, ILogger<Notifier> logger) : INotifier
{
    public const string ChangedEvent = "notifications";

    public async Task NotifyAsync(IReadOnlyCollection<Guid> userIds, Notice notice, CancellationToken cancellationToken)
    {
        if (userIds.Count == 0)
        {
            return;
        }

        try
        {
            var now = clock.UtcNow;
            var text = notice.Text.Length > Notification.MaxText ? notice.Text[..(Notification.MaxText - 1)] + "…" : notice.Text;
            var ids = userIds.Select(_ => Ids.New()).ToArray();
            var users = userIds.ToArray();
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO notifications.notifications (id, user_id, actor_id, kind, text, link, group_key, created_at)
                SELECT n.id, n.user_id, {notice.ActorId}, {notice.Kind}, {text}, {notice.Link}, {notice.GroupKey}, {now}
                FROM unnest({ids}, {users}) AS n(id, user_id)
                ON CONFLICT (user_id, group_key) WHERE read_at IS NULL AND group_key IS NOT NULL
                DO UPDATE SET actor_id = excluded.actor_id, kind = excluded.kind, text = excluded.text, link = excluded.link, created_at = excluded.created_at
                """, cancellationToken).ConfigureAwait(false);

            // Old lines go as new ones arrive, so nothing needs a clean-up job.
            var oldest = now.AddDays(-Notification.KeepDays);
            await db.Notifications.Where(n => users.Contains(n.UserId) && n.CreatedAt < oldest).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            LogFailed(ex, notice.Kind);
            return;
        }

        await live.SendAsync(userIds, ChangedEvent, new { }).ConfigureAwait(false);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "A {Kind} notification could not be saved")]
    private partial void LogFailed(Exception ex, string kind);
}
