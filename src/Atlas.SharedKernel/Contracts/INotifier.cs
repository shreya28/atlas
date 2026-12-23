namespace Atlas.SharedKernel.Contracts;

/// <summary>
/// Something to tell a person inside Atlas. <see cref="ActorId"/> is whose action it was, so that the notice goes when
/// that account is deleted. While a notice with the same <see cref="GroupKey"/> is unread, a new one replaces it, so a
/// busy chat shows one line and not fifty.
/// </summary>
public sealed record Notice(string Kind, string Text, string? Link, Guid? ActorId, string? GroupKey = null);

/// <summary>Sends in-app notifications (implemented by Notifications). Never throws: the action it reports has already happened.</summary>
public interface INotifier
{
    Task NotifyAsync(IReadOnlyCollection<Guid> userIds, Notice notice, CancellationToken cancellationToken);
}
